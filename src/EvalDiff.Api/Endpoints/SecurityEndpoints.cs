using EvalDiff.Application.Security;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Endpoints;

public sealed class SecurityEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/security")
            .WithTags("SecurityRedTeaming");

        group.MapGet("/vectors", ListVectors)
            .WithName("ListOwaspAttackVectors")
            .Produces<IReadOnlyList<AttackVectorDto>>(StatusCodes.Status200OK);

        group.MapPost("/runs", TriggerRunAsync)
            .WithName("TriggerRedTeamRun")
            .Produces<RedTeamRunDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest);

        group.MapGet("/runs", ListRunsAsync)
            .WithName("ListRedTeamRuns")
            .Produces<PagedRedTeamRunsDto>(StatusCodes.Status200OK);

        group.MapGet("/runs/{runId:guid}", GetRunByIdAsync)
            .WithName("GetRedTeamRunById")
            .Produces<RedTeamRunDto>(StatusCodes.Status200OK)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound);
    }

    private static IResult ListVectors(IRedTeamService redTeamService) =>
        Results.Ok(redTeamService.ListAttackVectors());

    private static async Task<IResult> TriggerRunAsync(
        TriggerRedTeamRunCommand command,
        IRedTeamService redTeamService,
        CancellationToken cancellationToken)
    {
        var result = await redTeamService.ExecuteRunAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/security/runs/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> ListRunsAsync(
        int? limit,
        int? offset,
        string? modelName,
        IRedTeamService redTeamService,
        CancellationToken cancellationToken)
    {
        var paged = await redTeamService.ListRunsAsync(
            limit ?? 20,
            offset ?? 0,
            modelName,
            cancellationToken);
        return Results.Ok(paged);
    }

    private static async Task<IResult> GetRunByIdAsync(
        Guid runId,
        IRedTeamService redTeamService,
        CancellationToken cancellationToken)
    {
        var result = await redTeamService.GetRunByIdAsync(runId, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Ok(result.Value);
    }
}
