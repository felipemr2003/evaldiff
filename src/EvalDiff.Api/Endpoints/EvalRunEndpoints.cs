using EvalDiff.Application.Evaluations;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Endpoints;

public sealed class EvalRunEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/runs")
            .WithTags("EvalRuns");

        group.MapPost("/", TriggerAsync)
            .WithName("TriggerEvalRun")
            .Produces<EvalRunDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/compare", CompareAsync)
            .WithName("CompareEvalRuns")
            .Produces<RunComparisonDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/{runId:guid}", GetByIdAsync)
            .WithName("GetEvalRunById")
            .Produces<EvalRunDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> TriggerAsync(
        TriggerEvalRunCommand command,
        IRunDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.DispatchAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/runs/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> CompareAsync(
        Guid baselineId,
        Guid candidateId,
        double? maxPassRateDrop,
        int? maxRegressions,
        double? maxP95LatencyIncreasePct,
        decimal? maxCostIncreasePct,
        int? maxFlakyCases,
        double? minPassAllKRate,
        IRunComparisonService comparisonService,
        CancellationToken cancellationToken)
    {
        var policy = new ReleaseGatePolicy(
            MaxPassRateDrop: maxPassRateDrop ?? 0.05,
            MaxRegressions: maxRegressions ?? 0,
            MaxP95LatencyIncreasePct: maxP95LatencyIncreasePct,
            MaxCostIncreasePct: maxCostIncreasePct,
            MaxFlakyCases: maxFlakyCases,
            MinPassAllKRate: minPassAllKRate);

        var result = await comparisonService.CompareRunsAsync(baselineId, candidateId, policy, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> GetByIdAsync(
        Guid runId,
        IEvaluationService evaluationService,
        CancellationToken cancellationToken)
    {
        var result = await evaluationService.GetRunByIdAsync(runId, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }
}
