using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Providers;
using EvalDiff.Domain.Datasets;
using EvalDiff.Infrastructure.Providers;
using Spectre.Console;

AnsiConsole.Write(new FigletText("EvalDiff").Color(Color.Cyan1));
AnsiConsole.MarkupLine("[grey]AI QA & LLM Regression Engine — V1 CLI Smoke Preview[/]");
AnsiConsole.WriteLine();

var client = new FakeLlmClient();
IEvaluator[] evaluators = [new ValidJsonEvaluator(), new ContainsExpectedEvaluator()];

var dataset = Dataset.Create("CLI Demo Suite", "Quick local smoke check").Value;
dataset.AddTestCase("How do I reset my password?", expectedOutput: "Simulated response", requireValidJson: true);
dataset.AddTestCase("What is my order status?", expectedOutput: "order status", requireValidJson: true);

var table = new Table().AddColumns("Test Case", "Model", "Status", "Cost (USD)");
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
        passed ? "[green]PASS[/]" : "[red]FAIL[/]",
        $"${response.CostUsd:F4}");
}

AnsiConsole.Write(table);
return allPassed ? 0 : 1;
