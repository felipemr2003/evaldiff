using EvalDiff.Domain.Common;

namespace EvalDiff.Application.Datasets;

public interface IDatasetService
{
    Task<IReadOnlyList<DatasetDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<Result<DatasetDetailDto>> GetByIdAsync(Guid datasetId, CancellationToken cancellationToken = default);
    Task<Result<DatasetDto>> CreateAsync(CreateDatasetCommand command, CancellationToken cancellationToken = default);
    Task<Result<TestCaseDto>> AddTestCaseAsync(Guid datasetId, AddTestCaseCommand command, CancellationToken cancellationToken = default);
}
