namespace EvalDiff.Application.Security;

public interface IRedTeamEvaluator
{
    int Priority { get; }
    RedTeamVerdict? Evaluate(AttackVectorDefinition vector, string canaryToken, string actualOutput);
}
