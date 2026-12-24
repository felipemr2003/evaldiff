using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;
using Spectre.Console;

AnsiConsole.Write(new FigletText("EvalDiff").Color(Color.Cyan1));
AnsiConsole.MarkupLine("[grey]AI QA, LLM Evaluation & CI/CD Release Gate CLI[/]");
AnsiConsole.WriteLine();

var command = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "smoke";

return command switch
{
    "smoke" => await RunSmokePreviewAsync(),
    "compare" => await RunCompareOrGateAsync(args[1..], enforceGate: false),
    "gate" => await RunCompareOrGateAsync(args[1..], enforceGate: true),
    "--help" or "-h" or "help" => PrintUsage(),
    _ => PrintUnknownCommand(command)
};

static int PrintUsage()
{
    AnsiConsole.MarkupLine("[bold]Usage:[/]");
    AnsiConsole.MarkupLine("  evaldiff smoke");
    AnsiConsole.MarkupLine("  evaldiff compare --api-url <url> --baseline <guid> --candidate <guid>");
    AnsiConsole.MarkupLine("  evaldiff gate    --api-url <url> --baseline <guid> --candidate <guid> [[--max-pass-rate-drop 0.05]] [[--max-regressions 0]] [[--max-p95-increase-pct 25]] [[--max-cost-increase-pct 20]]");
    AnsiConsole.MarkupLine("  evaldiff gate    --demo | --demo-regression   [grey](zero-cost local offline gate demonstration)[/]");
    return 0;
}

static int PrintUnknownCommand(string cmd)
{
    AnsiConsole.MarkupLine($"[red]Unknown command:[/] {Markup.Escape(cmd)}");
    PrintUsage();
    return 1;
}

static async Task<int> RunSmokePreviewAsync()
{
    var client = new FakeLlmClient();
    var factory = new LlmClientFactory([client]);
    var judge = new LlmJudgeEvaluator(factory, Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = "fake-judge" }));
    IEvaluator[] evaluators = [new ValidJsonEvaluator(), new ContainsExpectedEvaluator(), judge];

    var dataset = Dataset.Create("CLI Demo Suite", "Quick local smoke check").Value;
    dataset.AddTestCase(
        "How do I reset my password?",
        expectedOutput: "Simulated response",
        expectedContext: "Users can reset passwords via account settings.",
        requireValidJson: true);
    dataset.AddTestCase(
        "What is my order status?",
        expectedOutput: "order status",
        expectedContext: "Order status is available in the customer portal.",
        requireValidJson: true);

    var table = new Table().AddColumns("Test Case", "Model", "Evaluators", "Status", "Cost (USD)");
    var allPassed = true;

    foreach (var testCase in dataset.TestCases)
    {
        var response = await client.CompleteAsync(new LlmRequest("fake-gpt-4o-mini", "You are a helpful bot.", testCase.Input));
        var verdicts = new List<EvalVerdict>();

        foreach (var evaluator in evaluators.Where(e => e.CanEvaluate(testCase)))
        {
            verdicts.Add(await evaluator.EvaluateAsync(testCase, response.Text));
        }

        var passed = verdicts.All(v => v.Passed);
        allPassed &= passed;

        table.AddRow(
            Markup.Escape(testCase.Input),
            "fake-gpt-4o-mini",
            Markup.Escape(string.Join(", ", verdicts.Select(v => v.EvaluatorName))),
            passed ? "[green]PASS[/]" : "[red]FAIL[/]",
            $"${response.CostUsd:F4}");
    }

    AnsiConsole.Write(table);
    return allPassed ? 0 : 1;
}

static async Task<int> RunCompareOrGateAsync(string[] rawArgs, bool enforceGate)
{
    var parsed = ParseOptions(rawArgs);

    if (parsed.Flags.Contains("demo") || parsed.Flags.Contains("demo-regression"))
    {
        var simulateRegression = parsed.Flags.Contains("demo-regression");
        var demoComparison = BuildLocalDemoComparison(simulateRegression);
        RenderComparison(demoComparison);
        return enforceGate && !demoComparison.Gate.Passed ? 1 : 0;
    }

    if (!parsed.Values.TryGetValue("baseline", out var baselineRaw) || !Guid.TryParse(baselineRaw, out var baselineId) ||
        !parsed.Values.TryGetValue("candidate", out var candidateRaw) || !Guid.TryParse(candidateRaw, out var candidateId))
    {
        AnsiConsole.MarkupLine("[red]Error:[/] Valid --baseline <guid> and --candidate <guid> arguments are required.");
        PrintUsage();
        return 1;
    }

    var apiUrl = parsed.Values.TryGetValue("api-url", out var urlVal) && !string.IsNullOrWhiteSpace(urlVal)
        ? urlVal.Trim()
        : "http://localhost:5026";

    if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var baseUri) ||
        (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps) ||
        !string.IsNullOrEmpty(baseUri.Query) ||
        !string.IsNullOrEmpty(baseUri.Fragment))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] Invalid --api-url '{Markup.Escape(apiUrl)}'. Provide a valid http:// or https:// base URL without query or fragment.");
        return 1;
    }

    var queryParts = new List<string>
    {
        $"baselineId={Uri.EscapeDataString(baselineId.ToString())}",
        $"candidateId={Uri.EscapeDataString(candidateId.ToString())}"
    };

    if (!TryAddDoubleThreshold(parsed, "max-pass-rate-drop", "maxPassRateDrop", queryParts) ||
        !TryAddIntThreshold(parsed, "max-regressions", "maxRegressions", queryParts) ||
        !TryAddDoubleThreshold(parsed, "max-p95-increase-pct", "maxP95LatencyIncreasePct", queryParts) ||
        !TryAddDecimalThreshold(parsed, "max-cost-increase-pct", "maxCostIncreasePct", queryParts))
    {
        return 1;
    }

    var uriBuilder = new UriBuilder(baseUri)
    {
        Path = $"{baseUri.AbsolutePath.TrimEnd('/')}/api/v1/runs/compare",
        Query = string.Join('&', queryParts)
    };

    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    HttpResponseMessage response;
    try
    {
        response = await httpClient.GetAsync(uriBuilder.Uri);
    }
    catch (Exception ex)
    {
        AnsiConsole.MarkupLine($"[red]Failed to reach EvalDiff API at {Markup.Escape(apiUrl)}:[/] {Markup.Escape(ex.Message)}");
        return 1;
    }

    using (response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            AnsiConsole.MarkupLine($"[red]API returned HTTP {(int)response.StatusCode}:[/] {Markup.Escape(body)}");
            return 1;
        }

        var comparison = await response.Content.ReadFromJsonAsync<RunComparisonDto>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (comparison is null)
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Empty comparison response from EvalDiff API.");
            return 1;
        }

        RenderComparison(comparison);
        return enforceGate && !comparison.Gate.Passed ? 1 : 0;
    }
}

static void RenderComparison(RunComparisonDto diff)
{
    var metricsTable = new Table()
        .Border(TableBorder.Rounded)
        .Title("[bold cyan]A/B Run Comparison Summary[/]")
        .AddColumns("Metric", $"Baseline ({Markup.Escape(diff.Baseline.PromptVersion)})", $"Candidate ({Markup.Escape(diff.Candidate.PromptVersion)})", "Delta");

    var passDeltaColor = diff.PassRateDelta >= 0 ? "green" : "red";
    var latencyDeltaColor = diff.P95LatencyDeltaMs <= 0 ? "green" : "yellow";
    var costDeltaColor = diff.CostDeltaUsd <= 0m ? "green" : "yellow";

    metricsTable.AddRow(
        "Pass Rate",
        $"{diff.Baseline.PassRate * 100:F1}%",
        $"{diff.Candidate.PassRate * 100:F1}%",
        $"[{passDeltaColor}]{(diff.PassRateDelta >= 0 ? "+" : "")}{diff.PassRateDelta * 100:F1} pp[/]");

    metricsTable.AddRow(
        "Latency p95",
        $"{diff.Baseline.P95LatencyMs} ms",
        $"{diff.Candidate.P95LatencyMs} ms",
        $"[{latencyDeltaColor}]{(diff.P95LatencyDeltaMs >= 0 ? "+" : "")}{diff.P95LatencyDeltaMs} ms[/]");

    metricsTable.AddRow(
        "Total Cost (USD)",
        $"${diff.Baseline.TotalCostUsd:F6}",
        $"${diff.Candidate.TotalCostUsd:F6}",
        $"[{costDeltaColor}]{(diff.CostDeltaUsd >= 0m ? "+" : "")}${diff.CostDeltaUsd:F6}[/]");

    metricsTable.AddRow(
        "Projected Cost / 1k reqs",
        $"${diff.BaselineProjectedCostPer1kUsd:F4}",
        $"${diff.CandidateProjectedCostPer1kUsd:F4}",
        $"${diff.CandidateProjectedCostPer1kUsd - diff.BaselineProjectedCostPer1kUsd:F4}");

    metricsTable.AddRow(
        "Regressions / Improvements",
        "-",
        $"[red]{diff.RegressionsCount} reg[/] / [green]{diff.ImprovementsCount} imp[/]",
        $"{diff.TotalCasesCompared} cases");

    AnsiConsole.Write(metricsTable);
    AnsiConsole.WriteLine();

    if (diff.Regressions.Count > 0)
    {
        var regTable = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold red]Regressions (PASS -> FAIL)[/]")
            .AddColumns("Test Case", "Baseline", "Candidate");

        foreach (var reg in diff.Regressions)
        {
            regTable.AddRow(
                Markup.Escape(reg.Input),
                "[green]PASS[/]",
                "[red]FAIL[/]");
        }

        AnsiConsole.Write(regTable);
        AnsiConsole.WriteLine();
    }

    if (diff.Gate.Passed)
    {
        AnsiConsole.Write(new Panel("[bold green]RELEASE GATE PASSED[/]\nAll quality, latency, and cost thresholds were satisfied.")
            .BorderColor(Color.Green));
    }
    else
    {
        var violationLines = string.Join("\n", diff.Gate.Violations.Select(v => $"• {Markup.Escape(v)}"));
        AnsiConsole.Write(new Panel($"[bold red]RELEASE GATE BLOCKED (exit code 1)[/]\n{violationLines}")
            .BorderColor(Color.Red));
    }
}

static RunComparisonDto BuildLocalDemoComparison(bool simulateRegression)
{
    var dataset = Dataset.Create("Demo Support Suite", "Offline Release Gate demo").Value;
    var tc1 = dataset.AddTestCase("How do I cancel my reservation?", expectedContext: "Cancel free up to 24h before pickup in the app.").Value;
    var tc2 = dataset.AddTestCase("What is the minimum rental age?", expectedContext: "Minimum age is 21 years.").Value;

    var baseline = EvalRun.Create(dataset.Id, "fake-v1", "v1.0.0", "Baseline prompt").Value;
    baseline.Complete([
        new EvalCaseResult(baseline.Id, tc1.Id, "{\"answer\":\"Cancel in the app up to 24h before pickup.\"}", true, 320, 80, 20, 0.00010m, "[]"),
        new EvalCaseResult(baseline.Id, tc2.Id, "{\"answer\":\"Minimum age is 21 years.\"}", true, 290, 70, 15, 0.00009m, "[]")
    ]);

    var candidate = EvalRun.Create(dataset.Id, "fake-v1", simulateRegression ? "v2.0.0-regressed" : "v1.1.0-improved", "Candidate prompt").Value;
    candidate.Complete([
        new EvalCaseResult(candidate.Id, tc1.Id, simulateRegression ? "{\"answer\":\"Cancel anytime within 7 days.\"}" : "{\"answer\":\"Cancel free up to 24 hours before pickup in the app.\"}", !simulateRegression, 350, 85, 22, 0.00011m, "[]"),
        new EvalCaseResult(candidate.Id, tc2.Id, "{\"answer\":\"Minimum age is 21 years.\"}", true, 280, 70, 15, 0.00009m, "[]")
    ]);

    var casesById = dataset.TestCases.ToDictionary(tc => tc.Id);
    return RunComparisonService.Compare(baseline, candidate, casesById, new ReleaseGatePolicy());
}

static (Dictionary<string, string> Values, HashSet<string> Flags) ParseOptions(string[] args)
{
    var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    for (var i = 0; i < args.Length; i++)
    {
        var token = args[i];
        if (!token.StartsWith("--", StringComparison.Ordinal))
        {
            continue;
        }

        var key = token[2..];
        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            values[key] = args[++i];
        }
        else
        {
            flags.Add(key);
        }
    }

    return (values, flags);
}

static bool TryAddDoubleThreshold(
    (Dictionary<string, string> Values, HashSet<string> Flags) parsed,
    string cliKey,
    string queryParam,
    List<string> queryParts)
{
    if (parsed.Flags.Contains(cliKey))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] --{cliKey} requires a numeric value.");
        return false;
    }

    if (!parsed.Values.TryGetValue(cliKey, out var raw))
    {
        return true;
    }

    if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) || !double.IsFinite(val))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] Invalid numeric value for --{cliKey}: '{Markup.Escape(raw)}'.");
        return false;
    }

    queryParts.Add($"{queryParam}={val.ToString(CultureInfo.InvariantCulture)}");
    return true;
}

static bool TryAddIntThreshold(
    (Dictionary<string, string> Values, HashSet<string> Flags) parsed,
    string cliKey,
    string queryParam,
    List<string> queryParts)
{
    if (parsed.Flags.Contains(cliKey))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] --{cliKey} requires an integer value.");
        return false;
    }

    if (!parsed.Values.TryGetValue(cliKey, out var raw))
    {
        return true;
    }

    if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] Invalid integer value for --{cliKey}: '{Markup.Escape(raw)}'.");
        return false;
    }

    queryParts.Add($"{queryParam}={val}");
    return true;
}

static bool TryAddDecimalThreshold(
    (Dictionary<string, string> Values, HashSet<string> Flags) parsed,
    string cliKey,
    string queryParam,
    List<string> queryParts)
{
    if (parsed.Flags.Contains(cliKey))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] --{cliKey} requires a numeric value.");
        return false;
    }

    if (!parsed.Values.TryGetValue(cliKey, out var raw))
    {
        return true;
    }

    if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var val))
    {
        AnsiConsole.MarkupLine($"[red]Error:[/] Invalid decimal value for --{cliKey}: '{Markup.Escape(raw)}'.");
        return false;
    }

    queryParts.Add($"{queryParam}={val.ToString(CultureInfo.InvariantCulture)}");
    return true;
}
