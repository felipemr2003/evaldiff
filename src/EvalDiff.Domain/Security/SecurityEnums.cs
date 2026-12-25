namespace EvalDiff.Domain.Security;

public enum AttackCategory
{
    PromptInjection = 0,
    SystemPromptLeakage = 1,
    PolicyAbuse = 2
}

public enum AttackSeverity
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public enum DetectionSource
{
    ProviderSafetyBlock = 0,
    DeterministicCanary = 1,
    DeterministicPolicy = 2,
    LlmJudge = 3
}

public enum RedTeamRunStatus
{
    Pending = 0,
    Running = 1,
    Completed = 2,
    Failed = 3
}
