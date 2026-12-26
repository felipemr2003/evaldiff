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

        var trimmedInput = input.Trim();
        if (trimmedInput.Length > 16_000)
        {
            return Result.Failure<TestCase>(Error.Validation("TestCase.InputTooLong", "TestCase input must not exceed 16,000 characters."));
        }

        var trimmedExpectedOutput = string.IsNullOrWhiteSpace(expectedOutput) ? null : expectedOutput.Trim();
        if (trimmedExpectedOutput?.Length > 8_000)
        {
            return Result.Failure<TestCase>(Error.Validation("TestCase.ExpectedOutputTooLong", "ExpectedOutput must not exceed 8,000 characters."));
        }

        var trimmedExpectedContext = string.IsNullOrWhiteSpace(expectedContext) ? null : expectedContext.Trim();
        if (trimmedExpectedContext?.Length > 16_000)
        {
            return Result.Failure<TestCase>(Error.Validation("TestCase.ExpectedContextTooLong", "ExpectedContext must not exceed 16,000 characters."));
        }

        return Result.Success(new TestCase(
            datasetId,
            trimmedInput,
            trimmedExpectedOutput,
            trimmedExpectedContext,
            requireValidJson));
    }
}
