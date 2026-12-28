using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Evaluations;

public sealed class EvalRun : BaseEntity
{
    public const int MaxTrialsPerCase = 10;

    private readonly List<EvalCaseResult> _results = [];

    private EvalRun() { }

    private EvalRun(
        Guid datasetId,
        string modelName,
        string promptVersion,
        string systemPrompt,
        int trialsPerCase,
        double temperature)
    {
        DatasetId = datasetId;
        ModelName = modelName;
        PromptVersion = promptVersion;
        SystemPrompt = systemPrompt;
        TrialsPerCase = trialsPerCase;
        Temperature = temperature;
        Status = EvalRunStatus.Pending;
    }

    public Guid DatasetId { get; private set; }
    public string ModelName { get; private set; } = string.Empty;
    public string PromptVersion { get; private set; } = string.Empty;
    public string SystemPrompt { get; private set; } = string.Empty;
    public int TrialsPerCase { get; private set; } = 1;
    public double Temperature { get; private set; }
    public EvalRunStatus Status { get; private set; }
    public double PassRate { get; private set; }
    public double PassAtKRate { get; private set; }
    public double PassAllKRate { get; private set; }
    public int FlakyCaseCount { get; private set; }
    public decimal TotalCostUsd { get; private set; }
    public long P95LatencyMs { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public IReadOnlyCollection<EvalCaseResult> Results => _results.AsReadOnly();

    public static Result<EvalRun> Create(
        Guid datasetId,
        string modelName,
        string promptVersion,
        string systemPrompt,
        int trialsPerCase = 1,
        double temperature = 0.0)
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

        if (trialsPerCase is < 1 or > MaxTrialsPerCase)
        {
            return Result.Failure<EvalRun>(
                Error.Validation(
                    "EvalRun.InvalidTrialsPerCase",
                    $"TrialsPerCase must be between 1 and {MaxTrialsPerCase}."));
        }

        if (!double.IsFinite(temperature) || temperature is < 0.0 or > 1.0)
        {
            return Result.Failure<EvalRun>(
                Error.Validation(
                    "EvalRun.InvalidTemperature",
                    "Temperature must be a finite number between 0.0 and 1.0 for cross-provider compatibility."));
        }

        var trimmedModel = modelName.Trim();
        if (trimmedModel.Length > 150)
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.ModelTooLong", "ModelName must not exceed 150 characters."));
        }

        var trimmedVersion = promptVersion.Trim();
        if (trimmedVersion.Length > 100)
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.PromptVersionTooLong", "PromptVersion must not exceed 100 characters."));
        }

        var safeSystemPrompt = systemPrompt ?? string.Empty;
        if (safeSystemPrompt.Length > 32_000)
        {
            return Result.Failure<EvalRun>(Error.Validation("EvalRun.SystemPromptTooLong", "SystemPrompt must not exceed 32,000 characters."));
        }

        return Result.Success(new EvalRun(
            datasetId,
            trimmedModel,
            trimmedVersion,
            safeSystemPrompt,
            trialsPerCase,
            Math.Round(temperature, 4)));
    }

    public void MarkRunning()
    {
        Status = EvalRunStatus.Running;
        Touch();
    }

    public bool TryMarkRunning()
    {
        if (Status != EvalRunStatus.Pending)
        {
            return false;
        }

        Status = EvalRunStatus.Running;
        Touch();
        return true;
    }

    public bool TryMarkCancelled(string? reason = null)
    {
        if (Status is EvalRunStatus.Completed or EvalRunStatus.Failed or EvalRunStatus.Cancelled)
        {
            return false;
        }

        var trimmed = string.IsNullOrWhiteSpace(reason) ? "Cancelled by user request." : reason.Trim();
        Status = EvalRunStatus.Cancelled;
        FailureReason = trimmed.Length > 500 ? trimmed[..500] : trimmed;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
        return true;
    }

    public void Complete(IEnumerable<EvalCaseResult> caseResults)
    {
        var list = caseResults.ToList();
        _results.Clear();
        _results.AddRange(list);

        if (list.Count > 0)
        {
            // Mean empirical trial pass rate (unbiased pass@1 across all cases, unrounded per-case ratio)
            PassRate = Math.Round(list.Average(r => r.PassedTrials / (double)Math.Max(1, r.TrialCount)), 4);
            // Capability: fraction of cases that passed at least 1 trial (pass@k)
            PassAtKRate = Math.Round(list.Count(r => r.PassedTrials >= 1) / (double)list.Count, 4);
            // Reliability consistency: fraction of cases that passed ALL k trials (pass^k)
            PassAllKRate = Math.Round(list.Count(r => r.Passed) / (double)list.Count, 4);
            FlakyCaseCount = list.Count(r => r.IsFlaky);

            TotalCostUsd = list.Sum(r => r.CostUsd);

            var sortedLatencies = list.Select(r => r.LatencyMs).OrderBy(x => x).ToArray();
            var p95Index = (int)Math.Ceiling(0.95 * sortedLatencies.Length) - 1;
            P95LatencyMs = sortedLatencies[Math.Clamp(p95Index, 0, sortedLatencies.Length - 1)];
        }
        else
        {
            PassRate = 0.0;
            PassAtKRate = 0.0;
            PassAllKRate = 0.0;
            FlakyCaseCount = 0;
            TotalCostUsd = 0m;
            P95LatencyMs = 0L;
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
