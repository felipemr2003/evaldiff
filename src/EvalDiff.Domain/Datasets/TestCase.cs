using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Datasets;

public sealed class TestCase : BaseEntity
{
    private TestCase() { }

    private TestCase(
        Guid datasetId,
        string input,
        string? expectedOutput,
        string? expectedContext,
        bool requireValidJson)
    {
        DatasetId = datasetId;
        Input = input;
        ExpectedOutput = expectedOutput;
        ExpectedContext = expectedContext;
        RequireValidJson = requireValidJson;
    }

    public Guid DatasetId { get; private set; }
    public string Input { get; private set; } = string.Empty;
    public string? ExpectedOutput { get; private set; }
    public string? ExpectedContext { get; private set; }
    public bool RequireValidJson { get; private set; }

    public static Result<TestCase> Create(
        Guid datasetId,
        string input,
        string? expectedOutput = null,
        string? expectedContext = null,
        bool requireValidJson = false)
    {
        if (datasetId == Guid.Empty)
        {
            return Result.Failure<TestCase>(Error.Validation("TestCase.InvalidDataset", "DatasetId is required."));
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            return Result.Failure<TestCase>(Error.Validation("TestCase.EmptyInput", "TestCase input is required."));
        }

        return Result.Success(new TestCase(
            datasetId,
            input.Trim(),
            expectedOutput?.Trim(),
            expectedContext?.Trim(),
            requireValidJson));
    }
}
