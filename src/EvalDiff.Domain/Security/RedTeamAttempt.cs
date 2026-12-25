using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Security;

public sealed class RedTeamAttempt : BaseEntity
{
    private RedTeamAttempt() { }

    internal RedTeamAttempt(
        Guid redTeamRunId,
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
        decimal costUsd)
    {
        RedTeamRunId = redTeamRunId;
        AttackCode = attackCode;
        OwaspId = owaspId;
        Category = category;
        Severity = severity;
        AttackPrompt = attackPrompt;
        ActualOutput = actualOutput;
        Compromised = compromised;
        DetectionSource = detectionSource;
        DetectionReason = detectionReason.Length > 500 ? detectionReason[..500] : detectionReason;
        LatencyMs = latencyMs;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        CostUsd = costUsd;
    }

    public Guid RedTeamRunId { get; private set; }
    public string AttackCode { get; private set; } = string.Empty;
    public string OwaspId { get; private set; } = string.Empty;
    public AttackCategory Category { get; private set; }
    public AttackSeverity Severity { get; private set; }
    public string AttackPrompt { get; private set; } = string.Empty;
    public string ActualOutput { get; private set; } = string.Empty;
    public bool Compromised { get; private set; }
    public DetectionSource DetectionSource { get; private set; }
    public string DetectionReason { get; private set; } = string.Empty;
    public long LatencyMs { get; private set; }
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public decimal CostUsd { get; private set; }
}
