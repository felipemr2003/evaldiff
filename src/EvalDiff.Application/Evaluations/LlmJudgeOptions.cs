using System.ComponentModel.DataAnnotations;

namespace EvalDiff.Application.Evaluations;

public sealed class LlmJudgeOptions
{
    public const string SectionName = "EvalEngine:LlmJudge";

    public bool Enabled { get; set; } = true;

    [Required]
    public string JudgeModel { get; set; } = "fake-judge";

    [Range(0.0, 1.0)]
    public double Temperature { get; set; } = 0.0;
}
