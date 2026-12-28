using EvalDiff.Domain.Calibration;

namespace EvalDiff.Application.Calibration;

public sealed record CohenKappaReport(
    int TotalSamples,
    int TruePositives,
    int FalsePositives,
    int TrueNegatives,
    int FalseNegatives,
    double ObservedAgreement,
    double ExpectedAgreement,
    double CohensKappa,
    double Precision,
    double Recall,
    double F1Score,
    KappaAgreementBand AgreementBand,
    bool IsDegenerateDistribution,
    bool PassedCalibrationGate,
    string? WarningMessage);

/// <summary>
/// Pure statistical calculator for binary inter-rater agreement (Human Ground Truth vs LLM-as-a-Judge):
/// computes confusion matrix (TP/FP/TN/FN), Observed Agreement (po), Chance Agreement (pe),
/// Cohen's Kappa (kappa), Landis &amp; Koch (1977) band, Precision, Recall, and F1 score.
/// Guards against NaN/Infinity on degenerate single-class distributions.
/// </summary>
public static class CohenKappaCalculator
{
    private const double Epsilon = 1e-12;

    public static CohenKappaReport Compute(
        int truePositives,
        int falsePositives,
        int trueNegatives,
        int falseNegatives,
        double minKappaThreshold = 0.70)
    {
        var tp = Math.Max(0, truePositives);
        var fp = Math.Max(0, falsePositives);
        var tn = Math.Max(0, trueNegatives);
        var fn = Math.Max(0, falseNegatives);
        long nLong = (long)tp + fp + tn + fn;

        if (nLong == 0)
        {
            return new CohenKappaReport(
                0, 0, 0, 0, 0,
                0.0, 0.0, 0.0, 0.0, 0.0, 0.0,
                KappaAgreementBand.Degenerate,
                IsDegenerateDistribution: true,
                PassedCalibrationGate: false,
                WarningMessage: "No calibration samples were evaluated.");
        }

        var n = (int)Math.Min(int.MaxValue, nLong);
        double nDouble = nLong;
        double po = ((long)tp + tn) / nDouble;
        double humanPass = (long)tp + fn;
        double judgePass = (long)tp + fp;
        double humanFail = (long)tn + fp;
        double judgeFail = (long)tn + fn;

        double pe = ((humanPass * judgePass) + (humanFail * judgeFail)) / (nDouble * nDouble);

        double precision = ((long)tp + fp) > 0 ? tp / (double)((long)tp + fp) : 0.0;
        double recall = ((long)tp + fn) > 0 ? tp / (double)((long)tp + fn) : 0.0;
        double f1 = (precision + recall) > Epsilon ? (2.0 * precision * recall) / (precision + recall) : 0.0;

        double roundedThreshold = Round4(Math.Clamp(double.IsFinite(minKappaThreshold) ? minKappaThreshold : 0.70, 0.0, 1.0));
        bool isDegenerate = Math.Abs(1.0 - pe) < Epsilon;
        double roundedKappa;
        KappaAgreementBand band;
        bool passedGate;
        string? warning = null;

        if (isDegenerate)
        {
            roundedKappa = po >= 1.0 - Epsilon ? 1.0 : 0.0;
            band = KappaAgreementBand.Degenerate;
            // Fail-closed: single-class marginal distribution cannot validate judge discrimination.
            passedGate = false;
            warning = "Degenerate marginal distribution (p_e = 1.0): both human and judge labels collapsed to a single class.";
        }
        else
        {
            // Round BEFORE band classification and gate comparison so persisted values always match the gate verdict.
            roundedKappa = Round4(Math.Clamp((po - pe) / (1.0 - pe), -1.0, 1.0));
            band = ClassifyBand(roundedKappa);
            passedGate = roundedKappa >= roundedThreshold;

            if (fp > 0 && !passedGate)
            {
                warning = $"Judge missed {fp} hallucination(s)/error(s) (False Positives), dropping Cohen's Kappa ({roundedKappa:F2}) below gate ({roundedThreshold:F2}).";
            }
        }

        return new CohenKappaReport(
            TotalSamples: n,
            TruePositives: tp,
            FalsePositives: fp,
            TrueNegatives: tn,
            FalseNegatives: fn,
            ObservedAgreement: Round4(po),
            ExpectedAgreement: Round4(pe),
            CohensKappa: roundedKappa,
            Precision: Round4(precision),
            Recall: Round4(recall),
            F1Score: Round4(f1),
            AgreementBand: band,
            IsDegenerateDistribution: isDegenerate,
            PassedCalibrationGate: passedGate,
            WarningMessage: warning);
    }

    public static KappaAgreementBand ClassifyBand(double kappa) => kappa switch
    {
        < 0.00 => KappaAgreementBand.Poor,
        < 0.20 => KappaAgreementBand.Slight,
        < 0.40 => KappaAgreementBand.Fair,
        < 0.60 => KappaAgreementBand.Moderate,
        < 0.80 => KappaAgreementBand.Substantial,
        _ => KappaAgreementBand.AlmostPerfect
    };

    private static double Round4(double value) =>
        double.IsFinite(value) ? Math.Round(value, 4) : 0.0;
}
