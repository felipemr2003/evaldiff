using EvalDiff.Application.Evaluations;
using EvalDiff.Domain.Evaluations;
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
            .Produces<EvalRunDto>(StatusCodes.Status202Accepted)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/async", EnqueueAsync)
            .WithName("EnqueueEvalRunAsync")
            .Produces<EvalRunDto>(StatusCodes.Status202Accepted)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/{runId:guid}/cancel", CancelAsync)
            .WithName("CancelEvalRun")
            .Produces<EvalRunDto>(StatusCodes.Status200OK)
            .Produces<EvalRunDto>(StatusCodes.Status202Accepted)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapGet("/compare", CompareAsync)
            .WithName("CompareEvalRuns")
            .Produces<RunComparisonDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/{runId:guid}", GetByIdAsync)
            .WithName("GetEvalRunById")
            .Produces<EvalRunDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/{runId:guid}/clusters", GetFailureClustersAsync)
            .WithName("GetEvalRunFailureClusters")
            .Produces<FailureClusteringReportDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> TriggerAsync(
        TriggerEvalRunCommand command,
        IRunDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var result = await dispatcher.DispatchAsync(command, cancellationToken);
        if (result.IsFailure)
        {
            return result.ToProblemDetails();
        }

        var location = $"/api/v1/runs/{result.Value.Id}";
        return string.Equals(result.Value.Status, EvalRunStatus.Pending.ToString(), StringComparison.Ordinal)
            ? Results.Accepted(location, result.Value)
            : Results.Created(location, result.Value);
    }

    private static async Task<IResult> EnqueueAsync(
        TriggerEvalRunCommand command,
        IEvaluationService evaluationService,
        CancellationToken cancellationToken)
    {
        var result = await evaluationService.EnqueueRunAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Accepted($"/api/v1/runs/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> CancelAsync(
        Guid runId,
        IEvaluationService evaluationService,
        CancellationToken cancellationToken)
    {
        var result = await evaluationService.CancelRunAsync(runId, cancellationToken);
        if (result.IsFailure)
        {
            return result.ToProblemDetails();
        }

        return string.Equals(result.Value.Status, EvalRunStatus.Cancelled.ToString(), StringComparison.Ordinal)
            ? Results.Ok(result.Value)
            : Results.Accepted($"/api/v1/runs/{result.Value.Id}", result.Value);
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

    private static async Task<IResult> GetFailureClustersAsync(
        Guid runId,
        double? similarityThreshold,
        IFailureClusteringService clusteringService,
        CancellationToken cancellationToken)
    {
        var result = await clusteringService.ClusterRunFailuresAsync(
            runId,
            similarityThreshold ?? 0.45,
            cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }
}
