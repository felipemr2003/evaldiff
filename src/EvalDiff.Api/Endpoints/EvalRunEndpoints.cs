using EvalDiff.Api.Contracts;
using EvalDiff.Api.Extensions;
using EvalDiff.Core.Common;
using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;

namespace EvalDiff.Api.Endpoints;

public static class EvalRunEndpoints
{
    public static IEndpointRouteBuilder MapEvalRunEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/runs").WithTags("EvalRuns");

        group.MapPost("/", async (
            TriggerEvalRunRequest request,
            IRunDispatcher dispatcher,
            CancellationToken ct) =>
        {
            var runResult = await dispatcher.DispatchAsync(
                request.DatasetId,
                request.ModelName,
                request.PromptVersion,
                request.SystemPrompt,
                ct);

            if (runResult.IsFailure)
            {
                return runResult.ToProblemDetails();
            }

            return Results.Created($"/api/runs/{runResult.Value.Id}", ToResponse(runResult.Value));
        });

        group.MapGet("/{runId:guid}", async (
            Guid runId,
            IEvalRunRepository repo,
            CancellationToken ct) =>
        {
            var run = await repo.GetByIdWithResultsAsync(runId, ct);
            if (run is null)
            {
                return Result.Failure(Error.NotFound("EvalRun.NotFound", $"EvalRun '{runId}' was not found."))
                    .ToProblemDetails();
            }

            return Results.Ok(ToResponse(run));
        });

        return app;
    }

    private static EvalRunResponse ToResponse(EvalRun run) =>
        new(
            run.Id,
            run.DatasetId,
            run.ModelName,
            run.PromptVersion,
            run.Status.ToString(),
            run.PassRate,
            run.TotalCostUsd,
            run.P95LatencyMs,
            run.CreatedAt,
            run.CompletedAt,
            run.Results.Select(r => new EvalCaseResultResponse(
                r.Id,
                r.TestCaseId,
                r.ActualOutput,
                r.Passed,
                r.LatencyMs,
                r.InputTokens,
                r.OutputTokens,
                r.CostUsd,
                r.VerdictsJson)).ToList());
}
