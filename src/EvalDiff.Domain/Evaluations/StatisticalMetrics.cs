namespace EvalDiff.Domain.Evaluations;

/// <summary>
/// Pure mathematical helpers for non-deterministic LLM evaluation metrics:
/// - Unbiased pass@m estimator (Chen et al., 2021) using overflow-free iterative product
/// - Reliability consistency pass^m (Anthropic, 2024)
/// - Finite-safe rounding helpers preventing NaN/Infinity propagation
/// </summary>
public static class StatisticalMetrics
{
    /// <summary>
    /// Computes the unbiased Chen et al. (2021) pass@m estimator from n total trials with c successes:
    /// pass@m = 1 - C(n - c, m) / C(n, m) = 1 - prod_{j=0}^{m-1} (n - c - j) / (n - j).
    /// </summary>
    public static double ComputePassAtM(int totalTrials, int passedTrials, int m)
    {
        if (totalTrials <= 0 || m <= 0)
        {
            return 0.0;
        }

        var c = Math.Clamp(passedTrials, 0, totalTrials);
        var effectiveM = Math.Clamp(m, 1, totalTrials);

        if (totalTrials - c < effectiveM)
        {
            return 1.0;
        }

        if (c == 0)
        {
            return 0.0;
        }

        double failProduct = 1.0;
        for (var j = 0; j < effectiveM; j++)
        {
            failProduct *= (double)(totalTrials - c - j) / (totalTrials - j);
        }

        return Math.Round(Math.Clamp(1.0 - failProduct, 0.0, 1.0), 4);
    }

    /// <summary>
    /// Computes reliability consistency pass^m = (c / n)^m (probability of m consecutive independent passes).
    /// </summary>
    public static double ComputePassPowM(int totalTrials, int passedTrials, int m)
    {
        if (totalTrials <= 0 || m <= 0)
        {
            return 0.0;
        }

        var c = Math.Clamp(passedTrials, 0, totalTrials);
        var p = c / (double)totalTrials;
        return Math.Round(Math.Clamp(Math.Pow(p, m), 0.0, 1.0), 4);
    }

    /// <summary>
    /// Computes Bernoulli trial variance p * (1 - p) for a case's empirical pass rate (0.0 = stable, 0.25 = maximally flaky).
    /// </summary>
    public static double ComputeBernoulliVariance(int totalTrials, int passedTrials)
    {
        if (totalTrials <= 1)
        {
            return 0.0;
        }

        var c = Math.Clamp(passedTrials, 0, totalTrials);
        var p = c / (double)totalTrials;
        return Math.Round(Math.Clamp(p * (1.0 - p), 0.0, 0.25), 4);
    }
}
