using EvalDiff.Application.Flywheel;
using Microsoft.AspNetCore.Mvc;

namespace EvalDiff.Api.Endpoints;

public sealed class FlywheelEndpoints : IEndpointModule
{
    public void MapEndpoints(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/flywheel")
            .WithTags("DataFlywheel");

        group.MapPost("/promote-eval-result", PromoteEvalResultAsync)
            .WithName("PromoteEvalResultToTestCase")
            .Produces<FlywheelPromotionDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);

        group.MapPost("/promote-redteam-attempt", PromoteRedTeamAttemptAsync)
            .WithName("PromoteRedTeamAttemptToTestCase")
            .Produces<FlywheelPromotionDto>(StatusCodes.Status201Created)
            .Produces<ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces<ProblemDetails>(StatusCodes.Status404NotFound)
            .Produces<ProblemDetails>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> PromoteEvalResultAsync(
        PromoteEvalResultCommand command,
        IFlywheelService flywheelService,
        CancellationToken cancellationToken)
    {
        var result = await flywheelService.PromoteEvalResultAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/datasets/{result.Value.TargetDatasetId}", result.Value);
    }

    private static async Task<IResult> PromoteRedTeamAttemptAsync(
        PromoteRedTeamAttemptCommand command,
        IFlywheelService flywheelService,
        CancellationToken cancellationToken)
    {
        var result = await flywheelService.PromoteRedTeamAttemptAsync(command, cancellationToken);
        return result.IsFailure
            ? result.ToProblemDetails()
            : Results.Created($"/api/v1/datasets/{result.Value.TargetDatasetId}", result.Value);
    }
}
