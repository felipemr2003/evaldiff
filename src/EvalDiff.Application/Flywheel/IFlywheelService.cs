using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Flywheel;

public interface IFlywheelService
{
    Task<Result<FlywheelPromotionDto>> PromoteEvalResultAsync(
        PromoteEvalResultCommand command,
        CancellationToken cancellationToken = default);

    Task<Result<FlywheelPromotionDto>> PromoteRedTeamAttemptAsync(
        PromoteRedTeamAttemptCommand command,
        CancellationToken cancellationToken = default);
}
