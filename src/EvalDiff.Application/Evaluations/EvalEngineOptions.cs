using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Application.Evaluations;

public sealed class EvalEngineOptions
{
    public const string SectionName = "EvalEngine";

    [Range(1, 50)]
    public int MaxConcurrency { get; set; } = 5;

    [Range(1, 1000)]
    public int MaxTotalTrialsPerRun { get; set; } = 250;
}
