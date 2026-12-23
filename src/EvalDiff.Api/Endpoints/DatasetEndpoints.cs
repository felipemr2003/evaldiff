using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Endpoints;

public sealed class DatasetEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/datasets")
            .WithTags("Datasets");

        group.MapGet("/", ListAsync)
            .WithName("ListDatasets")
            .Produces<IReadOnlyList<DatasetDto>>(StatusCodes.Status200OK);

        group.MapGet("/{datasetId:guid}", GetByIdAsync)
            .WithName("GetDatasetById")
            .Produces<DatasetDetailDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);

        group.MapGet("/{datasetId:guid}/runs", ListRunsByDatasetAsync)
            .WithName("ListRunsByDataset")
            .Produces<IReadOnlyList<EvalRunSummaryDto>>(StatusCodes.Status200OK);

        group.MapPost("/", CreateAsync)
            .WithName("CreateDataset")
            .Produces<DatasetDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapPost("/{datasetId:guid}/cases", AddTestCaseAsync)
            .WithName("AddTestCase")
            .Produces<TestCaseDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> ListAsync(
        IDatasetService datasetService,
        CancellationToken cancellationToken)
    {
        var datasets = await datasetService.ListAsync(cancellationToken);
        return Results.Ok(datasets);
    }

    private static async Task<IResult> GetByIdAsync(
        Guid datasetId,
        IDatasetService datasetService,
        CancellationToken cancellationToken)
    {
        var result = await datasetService.GetByIdAsync(datasetId, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }

    private static async Task<IResult> ListRunsByDatasetAsync(
        Guid datasetId,
        IEvaluationService evaluationService,
        CancellationToken cancellationToken)
    {
        var runs = await evaluationService.ListByDatasetAsync(datasetId, cancellationToken);
        return Results.Ok(runs);
    }

    private static async Task<IResult> CreateAsync(
        CreateDatasetCommand command,
        IDatasetService datasetService,
        CancellationToken cancellationToken)
    {
        var result = await datasetService.CreateAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/datasets/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> AddTestCaseAsync(
        Guid datasetId,
        AddTestCaseCommand command,
        IDatasetService datasetService,
        CancellationToken cancellationToken)
    {
        var result = await datasetService.AddTestCaseAsync(datasetId, command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/datasets/{datasetId}/cases/{result.Value.Id}", result.Value);
    }
}
