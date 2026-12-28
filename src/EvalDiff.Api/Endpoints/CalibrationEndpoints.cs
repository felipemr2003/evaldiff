using EvalDiff.Application.Calibration;
using EvalDiff.Application.Evaluations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EvalDiff.Api.Endpoints;

public sealed class CalibrationEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/calibration")
            .WithTags("JudgeCalibration");

        group.MapGet("/dataset", GetGoldenDataset)
            .WithName("GetGoldenCalibrationDataset")
            .Produces<CalibrationDatasetDto>(StatusCodes.Status200OK);

        group.MapPost("/runs", RunCalibrationAsync)
            .WithName("RunJudgeCalibration")
            .Produces<JudgeCalibrationRunDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("/runs", ListRunsAsync)
            .WithName("ListJudgeCalibrationRuns")
            .Produces<PagedCalibrationRunsDto>(StatusCodes.Status200OK);

        group.MapGet("/runs/{runId:guid}", GetRunByIdAsync)
            .WithName("GetJudgeCalibrationRunById")
            .Produces<JudgeCalibrationRunDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static IResult GetGoldenDataset(ICalibrationService calibrationService) =>
        Results.Ok(calibrationService.GetGoldenDataset());

    private static async Task<IResult> RunCalibrationAsync(
        RunCalibrationCommand command,
        ICalibrationService calibrationService,
        IOptions<EvalEngineOptions> engineOptions,
        CancellationToken cancellationToken)
    {
        var result = await calibrationService.RunCalibrationAsync(
            command,
            engineOptions.Value.MaxConcurrency,
            cancellationToken);

        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/calibration/runs/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> ListRunsAsync(
        int? limit,
        int? offset,
        string? judgeModel,
        ICalibrationService calibrationService,
        CancellationToken cancellationToken)
    {
        var paged = await calibrationService.ListRunsAsync(
            limit ?? 20,
            offset ?? 0,
            judgeModel,
            cancellationToken);
        return Results.Ok(paged);
    }

    private static async Task<IResult> GetRunByIdAsync(
        Guid runId,
        ICalibrationService calibrationService,
        CancellationToken cancellationToken)
    {
        var result = await calibrationService.GetRunByIdAsync(runId, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }
}
