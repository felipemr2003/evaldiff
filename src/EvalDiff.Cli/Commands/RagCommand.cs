using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Rag;
using Spectre.Console;

namespace EvalDiff.Cli.Commands;

public static class RagCommand
{
    private static readonly HashSet<string> AllowedValueOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mode", "top-k"
    };

    private static readonly HashSet<string> AllowedBooleanFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "demo", "demo-degraded"
    };

    public static async Task<int> ExecuteAsync(string[] rawArgs)
    {
        if (!TryParseOptions(rawArgs, out var values, out var flags, out var parseError))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] {Markup.Escape(parseError)}");
            return 1;
        }

        if (!flags.Contains("demo") && !flags.Contains("demo-degraded"))
        {
            AnsiConsole.MarkupLine("[red]Error:[/] Specify --demo or --demo-degraded.");
            return 1;
        }

        var mode = values.TryGetValue("mode", out var rawMode) ? rawMode.Trim() : "Hybrid";
        if (!Enum.TryParse<RagRetrievalMode>(mode, ignoreCase: true, out var parsedMode) || !Enum.IsDefined(parsedMode))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Invalid --mode '{Markup.Escape(mode)}'. Allowed values: Hybrid, Dense, Sparse.");
            return 1;
        }

        var topK = 3;
        if (values.TryGetValue("top-k", out var rawTopK) &&
            (!int.TryParse(rawTopK, out topK) || topK is < 1 or > 10))
        {
            AnsiConsole.MarkupLine($"[red]Error:[/] Invalid --top-k '{Markup.Escape(rawTopK)}'. Must be between 1 and 10.");
            return 1;
        }

        var simulateDegraded = flags.Contains("demo-degraded");
        var ragService = new RagDiagnosticService(new HashEmbeddingClient());
        var suite = await ragService.RunDemoSuiteAsync(simulateDegraded, parsedMode.ToString(), topK);

        RenderSuite(suite);
        return suite.PassedSuiteGate ? 0 : 1;
    }

    private static void RenderSuite(RagSuiteResultDto suite)
    {
        var summary = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold cyan]RAG Hybrid Retrieval (RRF) & Root-Cause Diagnostics[/]")
            .AddColumns("Metric", "Value");

        summary.AddRow("Suite", Markup.Escape(suite.SuiteName));
        summary.AddRow("Retrieval Mode / Embeddings", $"{Markup.Escape(suite.RetrievalMode)} · {Markup.Escape(suite.EmbeddingProvider)}");
        summary.AddRow("Avg Context Recall / Faithfulness", $"{suite.AverageContextRecall * 100:F1}% / {suite.AverageFaithfulness * 100:F1}%");
        summary.AddRow("Root-Cause Breakdown",
            $"[green]Healthy={suite.HealthyCount}[/] · [yellow]RetrievalFailure={suite.RetrievalFailureCount}[/] · [red]GenerationHallucination={suite.GenerationHallucinationCount}[/] · [red]Both={suite.BothDegradedCount}[/]");

        AnsiConsole.Write(summary);
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .Title("[bold]Scenario Diagnostics (Retrieval vs. Generation)[/]")
            .AddColumns("Code", "Scenario", "Recall", "Faithfulness", "Diagnosis", "Top Chunk");

        foreach (var sc in suite.Scenarios)
        {
            var r = sc.Result;
            var diagColor = r.Diagnosis switch
            {
                "Healthy" => "green",
                "RetrievalFailure" => "yellow",
                _ => "red"
            };
            var topChunk = r.RetrievedChunks.FirstOrDefault()?.ChunkId ?? "-";
            table.AddRow(
                Markup.Escape(sc.Code),
                Markup.Escape(sc.Title),
                $"{r.ContextRecall * 100:F0}%",
                $"{r.GenerationFaithfulness * 100:F0}%",
                $"[{diagColor}]{Markup.Escape(r.Diagnosis)}[/]",
                Markup.Escape(topChunk));
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        if (suite.PassedSuiteGate)
        {
            AnsiConsole.Write(new Panel("[bold green]RAG DIAGNOSTIC GATE PASSED[/]\nAll scenarios retrieved ground-truth chunks with grounded generation.")
                .BorderColor(Color.Green));
        }
        else
        {
            AnsiConsole.Write(new Panel(
                $"[bold red]RAG DIAGNOSTIC GATE FAILED (exit code 1)[/]\nRetrieval Failures: {suite.RetrievalFailureCount} · Generation Hallucinations: {suite.GenerationHallucinationCount} · Both Degraded: {suite.BothDegradedCount}")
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
