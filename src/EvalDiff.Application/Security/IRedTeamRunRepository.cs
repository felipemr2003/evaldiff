using EvalDiff.Domain.Security;

namespace EvalDiff.Application.Security;

public interface IRedTeamRunRepository
{
    Task AddAsync(RedTeamRun run, CancellationToken cancellationToken = default);
    Task<RedTeamRun?> GetByIdWithAttemptsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<RedTeamAttempt?> GetAttemptByIdAsync(Guid attemptId, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<RedTeamRun> Items, int TotalCount)> ListPagedAsync(
        int limit,
        int offset,
        string? modelName = null,
        CancellationToken cancellationToken = default);
}
