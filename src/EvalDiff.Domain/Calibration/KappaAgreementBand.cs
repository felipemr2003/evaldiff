namespace EvalDiff.Domain.Calibration;

/// <summary>
/// Landis & Koch (1977) inter-rater agreement bands for Cohen's Kappa,
/// plus Degenerate when marginal distributions collapse (p_e == 1.0).
/// </summary>
public enum KappaAgreementBand
{
    Poor = 0,
    Slight = 1,
    Fair = 2,
    Moderate = 3,
    Substantial = 4,
    AlmostPerfect = 5,
    Degenerate = 6
}
