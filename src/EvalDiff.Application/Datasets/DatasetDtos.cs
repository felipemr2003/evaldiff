namespace EvalDiff.Application.Datasets;

public sealed record CreateDatasetCommand(string Name, string? Description);

public sealed record AddTestCaseCommand(
    string Input,
    string? ExpectedOutput,
    string? ExpectedContext,
    bool RequireValidJson = false);

public sealed record DatasetDto(
    Guid Id,
    string Name,
    string Description,
    DateTimeOffset CreatedAt);

public sealed record DatasetDetailDto(
    Guid Id,
    string Name,
    string Description,
    DateTimeOffset CreatedAt,
    IReadOnlyList<TestCaseDto> TestCases);

public sealed record TestCaseDto(
    Guid Id,
    Guid DatasetId,
    string Input,
    string? ExpectedOutput,
    string? ExpectedContext,
    bool RequireValidJson);
