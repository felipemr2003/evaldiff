using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Datasets;

public sealed class Dataset : BaseEntity
{
    private readonly List<TestCase> _testCases = [];

    private Dataset() { }

    private Dataset(string name, string description)
    {
        Name = name;
        Description = description;
    }

    public string Name { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public IReadOnlyCollection<TestCase> TestCases => _testCases.AsReadOnly();

    public static Result<Dataset> Create(string name, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Result.Failure<Dataset>(Error.Validation("Dataset.EmptyName", "Dataset name is required."));
        }

        return Result.Success(new Dataset(name.Trim(), description?.Trim() ?? string.Empty));
    }

    public Result<TestCase> AddTestCase(
        string input,
        string? expectedOutput = null,
        string? expectedContext = null,
        bool requireValidJson = false)
    {
        var testCaseResult = TestCase.Create(Id, input, expectedOutput, expectedContext, requireValidJson);
        if (testCaseResult.IsFailure)
        {
            return testCaseResult;
        }

        _testCases.Add(testCaseResult.Value);
        Touch();
        return testCaseResult;
    }
}
