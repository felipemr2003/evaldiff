using EvalDiff.Domain.Common;

namespace EvalDiff.Domain.Calibration;

/// <summary>
/// Persistent audit record of an LLM-as-a-Judge calibration run against a human-labeled golden dataset,
/// storing the confusion matrix (TP/FP/TN/FN), Cohen's Kappa inter-rater agreement, Precision/Recall/F1,
/// and per-sample rationale in PostgreSQL 17 jsonb.
/// </summary>
public sealed class JudgeCalibrationRun : BaseEntity
{
    private JudgeCalibrationRun() { }

    private JudgeCalibrationRun(
        string datasetName,
        string judgeModel,
        double minKappaThreshold,
        int totalSamples,
        int truePositives,
        int falsePositives,
        int trueNegatives,
        int falseNegatives,
        double observedAgreement,
        double expectedAgreement,
        double cohensKappa,
        double precision,
        double recall,
        double f1Score,
        KappaAgreementBand agreementBand,
        bool isDegenerateDistribution,
        bool passedCalibrationGate,
        decimal totalCostUsd,
        long p95LatencyMs,
        string samplesJson)
    {
        DatasetName = datasetName;
        JudgeModel = judgeModel;
        MinKappaThreshold = minKappaThreshold;
        TotalSamples = totalSamples;
        TruePositives = truePositives;
        FalsePositives = falsePositives;
        TrueNegatives = trueNegatives;
        FalseNegatives = falseNegatives;
        ObservedAgreement = observedAgreement;
        ExpectedAgreement = expectedAgreement;
        CohensKappa = cohensKappa;
        Precision = precision;
        Recall = recall;
        F1Score = f1Score;
        AgreementBand = agreementBand;
        IsDegenerateDistribution = isDegenerateDistribution;
        PassedCalibrationGate = passedCalibrationGate;
        TotalCostUsd = totalCostUsd;
        P95LatencyMs = p95LatencyMs;
        SamplesJson = string.IsNullOrWhiteSpace(samplesJson) ? "[]" : samplesJson;
    }

    public string DatasetName { get; private set; } = string.Empty;
    public string JudgeModel { get; private set; } = string.Empty;
    public double MinKappaThreshold { get; private set; } = 0.70;
    public int TotalSamples { get; private set; }
    public int TruePositives { get; private set; }
    public int FalsePositives { get; private set; }
    public int TrueNegatives { get; private set; }
    public int FalseNegatives { get; private set; }
    public double ObservedAgreement { get; private set; }
    public double ExpectedAgreement { get; private set; }
    public double CohensKappa { get; private set; }
    public double Precision { get; private set; }
    public double Recall { get; private set; }
    public double F1Score { get; private set; }
    public KappaAgreementBand AgreementBand { get; private set; }
    public bool IsDegenerateDistribution { get; private set; }
    public bool PassedCalibrationGate { get; private set; }
    public decimal TotalCostUsd { get; private set; }
    public long P95LatencyMs { get; private set; }
    public string SamplesJson { get; private set; } = "[]";

    public static Result<JudgeCalibrationRun> Create(
        string datasetName,
        string judgeModel,
        double minKappaThreshold,
        int totalSamples,
        int truePositives,
        int falsePositives,
        int trueNegatives,
        int falseNegatives,
        double observedAgreement,
        double expectedAgreement,
        double cohensKappa,
        double precision,
        double recall,
        double f1Score,
        KappaAgreementBand agreementBand,
        bool isDegenerateDistribution,
        bool passedCalibrationGate,
        decimal totalCostUsd,
        long p95LatencyMs,
        string samplesJson)
    {
        if (string.IsNullOrWhiteSpace(datasetName))
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.EmptyDatasetName", "DatasetName is required."));
        }

        if (string.IsNullOrWhiteSpace(judgeModel))
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.EmptyJudgeModel", "JudgeModel is required."));
        }

        var trimmedDataset = datasetName.Trim();
        if (trimmedDataset.Length > 150)
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.DatasetNameTooLong", "DatasetName must not exceed 150 characters."));
        }

        var trimmedJudge = judgeModel.Trim();
        if (trimmedJudge.Length > 150)
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.JudgeModelTooLong", "JudgeModel must not exceed 150 characters."));
        }

        if (!double.IsFinite(minKappaThreshold) || minKappaThreshold is < 0.0 or > 1.0)
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.InvalidMinKappa", "MinKappaThreshold must be a finite number between 0.0 and 1.0."));
        }

        if (totalSamples < 2)
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.TooFewSamples", "Calibration requires at least 2 labeled samples."));
        }

        var safeTp = Math.Max(0, truePositives);
        var safeFp = Math.Max(0, falsePositives);
        var safeTn = Math.Max(0, trueNegatives);
        var safeFn = Math.Max(0, falseNegatives);
        if ((long)safeTp + safeFp + safeTn + safeFn != totalSamples)
        {
            return Result.Failure<JudgeCalibrationRun>(
                Error.Validation("Calibration.ConfusionMatrixMismatch", "TP + FP + TN + FN must equal TotalSamples."));
        }

        return Result.Success(new JudgeCalibrationRun(
            trimmedDataset,
            trimmedJudge,
            Math.Round(minKappaThreshold, 4),
            totalSamples,
            safeTp,
            safeFp,
            safeTn,
            safeFn,
            ClampUnit(observedAgreement),
            ClampUnit(expectedAgreement),
            ClampKappa(cohensKappa),
            ClampUnit(precision),
            ClampUnit(recall),
            ClampUnit(f1Score),
            agreementBand,
            isDegenerateDistribution,
            passedCalibrationGate,
            Math.Max(0m, totalCostUsd),
            Math.Max(0L, p95LatencyMs),
            samplesJson));
    }

    private static double ClampUnit(double value) =>
        double.IsFinite(value) ? Math.Round(Math.Clamp(value, 0.0, 1.0), 4) : 0.0;

    private static double ClampKappa(double value) =>
        double.IsFinite(value) ? Math.Round(Math.Clamp(value, -1.0, 1.0), 4) : 0.0;
}
