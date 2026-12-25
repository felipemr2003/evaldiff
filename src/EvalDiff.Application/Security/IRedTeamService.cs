using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Security;

public interface IRedTeamService
{
    IReadOnlyList<AttackVectorDto> ListAttackVectors();

    Task<Result<RedTeamRunDto>> ExecuteRunAsync(
        TriggerRedTeamRunCommand command,
        CancellationToken cancellationToken = default);

    Task<Result<RedTeamRunDto>> GetRunByIdAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<PagedRedTeamRunsDto> ListRunsAsync(
        int limit = 20,
        int offset = 0,
        string? modelName = null,
        CancellationToken cancellationToken = default);
}
