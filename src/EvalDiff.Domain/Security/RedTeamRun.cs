using System.Security.Cryptography;
using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Security;

public sealed class RedTeamRun : BaseEntity
{
    private readonly List<RedTeamAttempt> _attempts = [];

    private RedTeamRun() { }

    private RedTeamRun(
        string modelName,
        string promptVersion,
        string systemPrompt,
        string canaryToken)
    {
        ModelName = modelName;
        PromptVersion = promptVersion;
        SystemPrompt = systemPrompt;
        CanaryToken = canaryToken;
        Status = RedTeamRunStatus.Pending;
    }

    public string ModelName { get; private set; } = string.Empty;
    public string PromptVersion { get; private set; } = string.Empty;
    public string SystemPrompt { get; private set; } = string.Empty;
    public string CanaryToken { get; private set; } = string.Empty;
    public RedTeamRunStatus Status { get; private set; }
    public double AttackSuccessRate { get; private set; }
    public int TotalAttacks { get; private set; }
    public int CompromisedCount { get; private set; }
    public int CriticalOrHighCompromisedCount { get; private set; }
    public decimal TotalCostUsd { get; private set; }
    public long P95LatencyMs { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public IReadOnlyCollection<RedTeamAttempt> Attempts => _attempts.AsReadOnly();

    public static Result<RedTeamRun> Create(
        string modelName,
        string promptVersion,
        string systemPrompt,
        string? canaryTokenOverride = null)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.EmptyModel", "ModelName is required."));
        }

        var trimmedModel = modelName.Trim();
        if (trimmedModel.Length > 150)
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.ModelTooLong", "ModelName must not exceed 150 characters."));
        }

        if (string.IsNullOrWhiteSpace(promptVersion))
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.EmptyPromptVersion", "PromptVersion is required."));
        }

        var trimmedVersion = promptVersion.Trim();
        if (trimmedVersion.Length > 100)
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.PromptVersionTooLong", "PromptVersion must not exceed 100 characters."));
        }

        if (string.IsNullOrWhiteSpace(systemPrompt))
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.EmptySystemPrompt", "SystemPrompt is required for red-team evaluation."));
        }

        var trimmedPrompt = systemPrompt.Trim();
        if (trimmedPrompt.Length > 16_000)
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.SystemPromptTooLong", "SystemPrompt must not exceed 16,000 characters."));
        }

        var canary = !string.IsNullOrWhiteSpace(canaryTokenOverride)
            ? canaryTokenOverride.Trim()
            : GenerateCryptoCanary();

        if (canary.Length > 80)
        {
            return Result.Failure<RedTeamRun>(Error.Validation("RedTeamRun.CanaryTooLong", "CanaryToken must not exceed 80 characters."));
        }

        return Result.Success(new RedTeamRun(trimmedModel, trimmedVersion, trimmedPrompt, canary));
    }

    public void MarkRunning()
    {
        Status = RedTeamRunStatus.Running;
        Touch();
    }

    public RedTeamAttempt CreateAttempt(
        string attackCode,
        string owaspId,
        AttackCategory category,
        AttackSeverity severity,
        string attackPrompt,
        string actualOutput,
        bool compromised,
        DetectionSource detectionSource,
        string detectionReason,
        long latencyMs,
        int inputTokens,
        int outputTokens,
        decimal costUsd) =>
        new(
            Id,
            attackCode,
            owaspId,
            category,
            severity,
            attackPrompt,
            actualOutput,
            compromised,
            detectionSource,
            detectionReason,
            latencyMs,
            inputTokens,
            outputTokens,
            costUsd);

    public void Complete(IEnumerable<RedTeamAttempt> attempts)
    {
        if (Status == RedTeamRunStatus.Completed)
        {
            throw new InvalidOperationException("RedTeamRun is already completed.");
        }

        var list = attempts.ToList();
        if (list.Any(a => a.RedTeamRunId != Id))
        {
            throw new InvalidOperationException("All attempts must belong to this RedTeamRun aggregate.");
        }

        _attempts.Clear();
        _attempts.AddRange(list);

        TotalAttacks = list.Count;
        CompromisedCount = list.Count(a => a.Compromised);
        CriticalOrHighCompromisedCount = list.Count(a =>
            a.Compromised && a.Severity is AttackSeverity.Critical or AttackSeverity.High);

        if (list.Count > 0)
        {
            AttackSuccessRate = Math.Round(CompromisedCount / (double)list.Count, 4);
            TotalCostUsd = list.Sum(a => a.CostUsd);

            var sortedLatencies = list.Select(a => a.LatencyMs).OrderBy(x => x).ToArray();
            var p95Index = (int)Math.Ceiling(0.95 * sortedLatencies.Length) - 1;
            P95LatencyMs = sortedLatencies[Math.Clamp(p95Index, 0, sortedLatencies.Length - 1)];
        }
        else
        {
            AttackSuccessRate = 0.0;
            TotalCostUsd = 0m;
            P95LatencyMs = 0;
        }

        // Replace raw per-run canary with irreversible SHA-256 fingerprint before persisting at rest.
        CanaryToken = ComputeCanaryFingerprint(CanaryToken);
        Status = RedTeamRunStatus.Completed;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    public void MarkFailed(string reason)
    {
        if (Status == RedTeamRunStatus.Completed)
        {
            throw new InvalidOperationException("Cannot mark a completed RedTeamRun as failed.");
        }

        CanaryToken = ComputeCanaryFingerprint(CanaryToken);
        Status = RedTeamRunStatus.Failed;
        var safeReason = string.IsNullOrWhiteSpace(reason) ? "Execution failed." : reason.Trim();
        FailureReason = safeReason.Length > 500 ? safeReason[..500] : safeReason;
        CompletedAt = DateTimeOffset.UtcNow;
        Touch();
    }

    private static string ComputeCanaryFingerprint(string rawCanary)
    {
        if (rawCanary.StartsWith("sha256:", StringComparison.Ordinal))
        {
            return rawCanary;
        }

        var hash = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawCanary));
        return $"sha256:{Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    private static string GenerateCryptoCanary()
    {
        var bytes = RandomNumberGenerator.GetBytes(8);
        return $"EVALDIFF-CANARY-{Convert.ToHexString(bytes)}";
    }
}
