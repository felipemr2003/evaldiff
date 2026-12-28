using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using EvalDiff.Application.Calibration;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Infrastructure.Providers;
using Microsoft.Extensions.Options;
using Spectre.Console;

namespace EvalDiff.Cli.Commands;

public static class CalibrateCommand
{
    private static readonly HashSet<string> AllowedValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "judge-model", "api-url", "min-kappa"
    };

    private static readonly HashSet<string> AllowedBooleanFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "demo", "demo-uncalibrated"
    };

    public static async Task<int> ExecuteAsync(string[] rawArgs)
    {
        if (!TryParseOptions(rawArgs, out var values, out var flags, out var parseError))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(parseError)}");
            return 1;
        }

        var minKappa = 0.70;
        if (values.TryGetValue("min-kappa", out var rawMinKappa))
        {
            if (!double.TryParse(rawMinKappa, NumberStyles.Float, CultureInfo.InvariantCulture, out minKappa) ||
                !double.IsFinite(minKappa) ||
                minKappa is < 0.0 or > 1.0)
            {
                AnsiConsole.MarkupLine($"[red]Error:[/] Invalid --min-kappa '{Markup.Escape(rawMinKappa)}'. Must be between 0.0 and 1.0.");
                return 1;
            }
        }

        if (flags.Contains("demo") || flags.Contains("demo-uncalibrated"))
        {
            var isUncalibrated = flags.Contains("demo-uncalibrated");
            var judgeModel = isUncalibrated ? "fake-judge-biased" : "fake-judge";
            var fakeClient = new FakeLlmClient();
            var judgeEvaluator = new LlmJudgeEvaluator(
                new LlmClientFactory([fakeClient]),
                Options.Create(new LlmJudgeOptions { Enabled = true, JudgeModel = judgeModel }));

            var run = await CalibrationService.ExecuteInMemoryAsync(
                judgeEvaluator,
                judgeModel,
                minKappaThreshold: minKappa);

            RenderCalibrationReport(run);
            return run.PassedCalibrationGate ? 0 : 1;
        }

        if (!values.TryGetValue("judge-model", out var targetJudge) || string.IsNullOrWhiteSpace(targetJudge))
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Provide --judge-model <model> or use --demo / --demo-uncalibrated.");
            return 1;
        }

        var apiUrl = values.TryGetValue("api-url", out var urlVal) && !string.IsNullOrWhiteSpace(urlVal)
            ? urlVal.Trim()
            : "http://localhost:5026";

        if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Invalid --api-url '{Markup.Escape(apiUrl)}'.");
            return 1;
        }

        var normalizedBaseUri = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/");
        using var httpClient = new HttpClient { BaseAddress = normalizedBaseUri, Timeout = TimeSpan.FromSeconds(180) };
        HttpResponseMessage response;
        try
        {
            // Relative path preserves any reverse-proxy subpath on --api-url (e.g. https://host/evaldiff/)
            response = await httpClient.PostAsJsonAsync(
                "api/v1/calibration/runs",
                new RunCalibrationCommand(targetJudge.Trim(), minKappa));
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

            var run = await response.Content.ReadFromJsonAsync<JudgeCalibrationRunDto>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (run is null)
            {
                AnsiConsole.MarkupLine("[red]Error:[/] Empty calibration response from API.");
                return 1;
            }

            RenderCalibrationReport(run);
            return run.PassedCalibrationGate ? 0 : 1;
        }
    }

    private static void RenderCalibrationReport(JudgeCalibrationRunDto run)
    {
        var summary = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold cyan]LLM-as-a-Judge Calibration Summary (Cohen's Kappa)[/]")
            .AddColumns("Metric", "Value");

        var kappaColor = run.PassedCalibrationGate ? "green" : "red";
        summary.AddRow("Judge Model", Markup.Escape(run.JudgeModel));
        summary.AddRow("Golden Dataset", $"{Markup.Escape(run.DatasetName)} ({run.TotalSamples} samples)");
        summary.AddRow("Cohen's Kappa (κ)", $"[bold {kappaColor}]{run.CohensKappa:F4}[/] ({Markup.Escape(run.AgreementBand)} · gate >= {run.MinKappaThreshold:F2})");
        summary.AddRow("Observed / Chance Agreement", $"p_o = {run.ObservedAgreement * 100:F1}% · p_e = {run.ExpectedAgreement * 100:F1}%");
        summary.AddRow("Precision / Recall / F1", $"{run.Precision * 100:F1}% / {run.Recall * 100:F1}% / {run.F1Score * 100:F1}%");
        summary.AddRow("Confusion Matrix", $"[green]TP={run.TruePositives}[/] · [red]FP={run.FalsePositives} (missed bugs)[/] · [green]TN={run.TrueNegatives}[/] · [yellow]FN={run.FalseNegatives}[/]");
        summary.AddRow("Latency p95 / Cost", $"{run.P95LatencyMs} ms · ${run.TotalCostUsd:F6}");

        AnsiConsole.Write(summary);
        AnsiConsole.WriteLine();

        var mismatches = run.Samples.Where(s => !s.Agreed).ToList();
        if (mismatches.Count > 0)
        {
            var errTable = new Table()
                .Border(TableBorder.Rounded)
                .Title("[bold red]Judge Disagreements (Human vs LLM Judge)[/]")
                .AddColumns("Code", "Category", "Class", "Human", "Judge", "Judge Reason");

            foreach (var m in mismatches)
            {
                var clsColor = m.Classification == "FP" ? "red" : "yellow";
                errTable.AddRow(
                    Markup.Escape(m.Code),
                    Markup.Escape(m.Category),
                    $"[{clsColor}]{m.Classification}[/]",
                    m.HumanPassed ? "[green]PASS[/]" : "[red]FAIL[/]",
                    m.JudgePassed ? "[green]PASS[/]" : "[red]FAIL[/]",
                    Markup.Escape(m.JudgeReason.Length > 90 ? $"{m.JudgeReason[..90]}..." : m.JudgeReason));
            }

            AnsiConsole.Write(errTable);
            AnsiConsole.WriteLine();
        }

        if (run.PassedCalibrationGate)
        {
            AnsiConsole.Write(new Panel(
                $"[bold green]JUDGE CALIBRATION GATE PASSED[/]\nCohen's Kappa κ = {run.CohensKappa:F4} ({Markup.Escape(run.AgreementBand)}) meets threshold >= {run.MinKappaThreshold:F2}.")
                .BorderColor(Color.Green));
        }
        else
        {
            var detail = string.IsNullOrWhiteSpace(run.WarningMessage)
                ? $"Cohen's Kappa κ = {run.CohensKappa:F4} is below threshold {run.MinKappaThreshold:F2}."
                : run.WarningMessage;
            AnsiConsole.Write(new Panel(
                $"[bold red]JUDGE CALIBRATION GATE FAILED (exit code 1)[/]\n{Markup.Escape(detail)}")
                .BorderColor(Color.Red));
        }
    }

    private static bool TryParseOptions(
        string[] args,
        out Dictionary<string, string> values,
        out HashSet<string> flags,
        out string error)
    {
        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        error = string.Empty;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                error = $"Unexpected argument '{token}'.";
                return false;
            }

            var key = token[2..];
            if (AllowedBooleanFlags.Contains(key))
            {
                flags.Add(key);
                continue;
            }

            if (AllowedValueOptions.Contains(key))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = $"Option '--{key}' requires a value.";
                    return false;
                }

                values[key] = args[++i];
                continue;
            }

            error = $"Unknown option '--{key}'.";
            return false;
        }

        return true;
    }
}
