using EvalDiff.Domain.Calibration;

namespace EvalDiff.Application.Calibration;

public interface IJudgeCalibrationRunRepository
{
    Task AddAsync(JudgeCalibrationRun run, CancellationToken cancellationToken = default);
    Task<JudgeCalibrationRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<JudgeCalibrationRunSummaryDto> Items, int TotalCount)> ListSummariesAsync(
        int limit,
        int offset,
        string? judgeModel = null,
        CancellationToken cancellationToken = default);
}
