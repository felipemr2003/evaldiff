using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Application.Evaluations;

public enum EvalExecutionMode
{
    Sync = 0,
    Async = 1
}

public sealed class EvalEngineOptions
{
    public const string SectionName = "EvalEngine";

    public EvalExecutionMode ExecutionMode { get; set; } = EvalExecutionMode.Sync;

    [Range(1, 50)]
    public int MaxConcurrency { get; set; } = 5;

    [Range(1, 1000)]
    public int MaxTotalTrialsPerRun { get; set; } = 250;

    [Range(1, 2000)]
    public int MaxTotalTrialsPerAsyncRun { get; set; } = 1000;

    [Range(1, 1000)]
    public int JobQueueCapacity { get; set; } = 100;

    [Range(1, 10)]
    public int MaxConcurrentRuns { get; set; } = 2;
}
