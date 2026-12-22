using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Infrastructure.Providers;

public sealed class EvalEngineOptions
{
    public const string SectionName = "EvalEngine";

    [Range(1, 50)]
    public int MaxConcurrency { get; set; } = 5;
}
