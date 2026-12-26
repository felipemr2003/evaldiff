using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Domain.Common;
using EvalDiff.Domain.Datasets;

namespace EvalDiff.UnitTests.Datasets;

public sealed class DatasetServiceTests
{
    [Fact]
    public async Task CreateAsync_PersistsDataset_WhenValid()
    {
        var repo = new InMemoryDatasetRepository();
        var uow = new FakeUnitOfWork();
        var service = new DatasetService(repo, uow);

        var result = await service.CreateAsync(new CreateDatasetCommand("Support QA", "Customer support cases"));

        Assert.True(result.IsSuccess);
        Assert.Equal("Support QA", result.Value.Name);
        Assert.Equal(1, uow.SaveCalls);
    }

    [Fact]
    public async Task CreateAsync_ReturnsValidationError_WhenNameIsBlank()
    {
        var service = new DatasetService(new InMemoryDatasetRepository(), new FakeUnitOfWork());

        var result = await service.CreateAsync(new CreateDatasetCommand("   ", null));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsDatasetWithTestCases_WhenFound()
    {
        var repo = new InMemoryDatasetRepository();
        var uow = new FakeUnitOfWork();
        var service = new DatasetService(repo, uow);

        var created = await service.CreateAsync(new CreateDatasetCommand("Billing QA", "Billing tests"));
        await service.AddTestCaseAsync(created.Value.Id, new AddTestCaseCommand("Invoice?", "invoice", null, true));

        var detail = await service.GetByIdAsync(created.Value.Id);

        Assert.True(detail.IsSuccess);
        Assert.Equal("Billing QA", detail.Value.Name);
        Assert.Single(detail.Value.TestCases);
    }

    [Fact]
    public async Task GetByIdAsync_ReturnsNotFound_WhenMissing()
    {
        var service = new DatasetService(new InMemoryDatasetRepository(), new FakeUnitOfWork());

        var detail = await service.GetByIdAsync(Guid.NewGuid());

        Assert.True(detail.IsFailure);
        Assert.Equal(ErrorType.NotFound, detail.Error.Type);
    }

    private sealed class InMemoryDatasetRepository : IDatasetRepository
    {
        private readonly List<Dataset> _items = [];
        public Task<Dataset?> GetByIdWithCasesAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(_items.FirstOrDefault(d => d.Id == id));
        public Task<TestCase?> GetTestCaseByIdAsync(Guid testCaseId, CancellationToken ct = default) =>
            Task.FromResult(_items.SelectMany(d => d.TestCases).FirstOrDefault(tc => tc.Id == testCaseId));
        public Task<IReadOnlyList<Dataset>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Dataset>>(_items);
        public Task AddAsync(Dataset dataset, CancellationToken ct = default)
        {
            _items.Add(dataset);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveCalls { get; private set; }
        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            SaveCalls++;
            return Task.FromResult(1);
        }
    }
}
