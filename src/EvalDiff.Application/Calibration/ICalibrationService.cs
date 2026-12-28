using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Calibration;

public interface ICalibrationService
{
    CalibrationDatasetDto GetGoldenDataset();

    Task<Result<JudgeCalibrationRunDto>> RunCalibrationAsync(
        RunCalibrationCommand command,
        int maxConcurrency = 5,
        CancellationToken cancellationToken = default);

    Task<Result<JudgeCalibrationRunDto>> GetRunByIdAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    Task<PagedCalibrationRunsDto> ListRunsAsync(
        int limit = 20,
        int offset = 0,
        string? judgeModel = null,
        CancellationToken cancellationToken = default);
}
