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

        var trimmedName = name.Trim();
        if (trimmedName.Length > 200)
        {
            return Result.Failure<Dataset>(Error.Validation("Dataset.NameTooLong", "Dataset name must not exceed 200 characters."));
        }

        var trimmedDescription = description?.Trim() ?? string.Empty;
        if (trimmedDescription.Length > 1000)
        {
            return Result.Failure<Dataset>(Error.Validation("Dataset.DescriptionTooLong", "Dataset description must not exceed 1000 characters."));
        }

        return Result.Success(new Dataset(trimmedName, trimmedDescription));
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
