namespace EvalDiff.Api.Contracts;

public sealed record CreateDatasetRequest(string Name, string? Description);

public sealed record AddTestCaseRequest(
    string Input,
    string? ExpectedOutput,
    string? ExpectedContext,
    bool RequireValidJson = false);

public sealed record DatasetResponse(
    Guid Id,
    string Name,
    string Description,
    DateTimeOffset CreatedAt);

public sealed record TestCaseResponse(
    Guid Id,
    Guid DatasetId,
    string Input,
    string? ExpectedOutput,
    string? ExpectedContext,
    bool RequireValidJson);
