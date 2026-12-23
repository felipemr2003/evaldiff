using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.Application.Datasets;

public sealed class DatasetService(
    IDatasetRepository datasets,
    IUnitOfWork unitOfWork) : IDatasetService
{
    public async Task<IReadOnlyList<DatasetDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var items = await datasets.ListAsync(cancellationToken);
        return items
            .Select(d => new DatasetDto(d.Id, d.Name, d.Description, d.CreatedAt))
            .ToList();
    }

    public async Task<Result<DatasetDetailDto>> GetByIdAsync(
        Guid datasetId,
        CancellationToken cancellationToken = default)
    {
        var dataset = await datasets.GetByIdWithCasesAsync(datasetId, cancellationToken);
        if (dataset is null)
        {
            return Result.Failure<DatasetDetailDto>(
                Error.NotFound("Dataset.NotFound", $"Dataset '{datasetId}' was not found."));
        }

        var cases = dataset.TestCases
            .OrderBy(tc => tc.CreatedAt)
            .Select(tc => new TestCaseDto(
                tc.Id,
                tc.DatasetId,
                tc.Input,
                tc.ExpectedOutput,
                tc.ExpectedContext,
                tc.RequireValidJson))
            .ToList();

        return Result.Success(new DatasetDetailDto(
            dataset.Id,
            dataset.Name,
            dataset.Description,
            dataset.CreatedAt,
            cases));
    }

    public async Task<Result<DatasetDto>> CreateAsync(
        CreateDatasetCommand command,
        CancellationToken cancellationToken = default)
    {
        var created = Dataset.Create(command.Name, command.Description);
        if (created.IsFailure)
        {
            return Result.Failure<DatasetDto>(created.Error);
        }

        var dataset = created.Value;
        await datasets.AddAsync(dataset, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success(new DatasetDto(dataset.Id, dataset.Name, dataset.Description, dataset.CreatedAt));
    }

    public async Task<Result<TestCaseDto>> AddTestCaseAsync(
        Guid datasetId,
        AddTestCaseCommand command,
        CancellationToken cancellationToken = default)
    {
        var dataset = await datasets.GetByIdWithCasesAsync(datasetId, cancellationToken);
        if (dataset is null)
        {
            return Result.Failure<TestCaseDto>(
                Error.NotFound("Dataset.NotFound", $"Dataset '{datasetId}' was not found."));
        }

        var added = dataset.AddTestCase(
            command.Input,
            command.ExpectedOutput,
            command.ExpectedContext,
            command.RequireValidJson);

        if (added.IsFailure)
        {
            return Result.Failure<TestCaseDto>(added.Error);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var tc = added.Value;
        return Result.Success(new TestCaseDto(
            tc.Id,
            tc.DatasetId,
            tc.Input,
            tc.ExpectedOutput,
            tc.ExpectedContext,
            tc.RequireValidJson));
    }
}
