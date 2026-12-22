using EvalDiff.Core.Common;

namespace EvalDiff.Core.Entities;

public enum EvalRunStatus
{
    Pending,
    Running,
    Completed,
    Failed
}

public sealed class EvalRun : BaseEntity
{
    private readonly List<EvalCaseResult> _results = [];

    private EvalRun() { }

    private EvalRun(Guid datasetId, string modelName, string promptVersion, string systemPrompt)
    {
        DatasetId = datasetId;
        ModelName = modelName;
        PromptVersion = promptVersion;
        SystemPrompt = systemPrompt;
        Status = EvalRunStatus.Pending;
    }

    public Guid DatasetId { get; private set; }
    public string ModelName { get; private set; } = string.Empty;
    public string PromptVersion { get; private set; } = string.Empty;
    public string SystemPrompt { get; private set; } = string.Empty;
    public EvalRunStatus Status { get; private set; }
    public double PassRate { get; private set; }
    public decimal TotalCostUsd { get; private set; }
    public long P95LatencyMs { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public IReadOnlyCollection<EvalCaseResult> Results => _results.AsReadOnly();

    public static Result<EvalRun> Create(Guid datasetId, string modelName, string promptVersion, string systemPrompt)
    {
        if (datasetId == Guid.Empty)
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.InvalidDataset", "DatasetId is required."));
        }

        if (string.IsNullOrWhiteSpace(modelName))
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.EmptyModel", "ModelName is required."));
        }

        if (string.IsNullOrWhiteSpace(promptVersion))
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.EmptyPromptVersion", "PromptVersion is required."));
        }

        return Result.Success(new EvalRun(datasetId, modelName.Trim(), promptVersion.Trim(), systemPrompt ?? string.Empty));
    }

    public void MarkRunning()
    {
        Status = EvalRunStatus.Running;
        Touch();
    }

    public void Complete(IEnumerable<EvalCaseResult> caseResults)
    {
        var list = caseResults.ToList();
        _results.Clear();
        _results.AddRange(list);

        if (list.Count > 0)
        {
            PassRate = Math.Round(list.Count(r => r.Passed) / (double)list.Count, 4);
            TotalCostUsd = list.Sum(r => r.CostUsd);

            var sortedLatencies = list.Select(r => r.LatencyMs).OrderBy(x => x).ToArray();
            var p95Index = (int)Math.Ceiling(0.95 * sortedLatencies.Length) - 1;
            P95LatencyMs = sortedLatencies[Math.Clamp(p95Index, 0, sortedLatencies.Length - 1)];
        }

        Status = EvalRunStatus.Completed;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    public void MarkFailed(string reason)
    {
        Status = EvalRunStatus.Failed;
        FailureReason = reason;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
    }
}
