namespace EvalDiff.Application.Calibration;

public sealed record CalibrationGoldenSampleDto(
    string Code,
    string Category,
    string Input,
    string ExpectedContext,
    string ActualOutput,
    bool HumanPassed,
    string HumanRationale);

public sealed record CalibrationDatasetDto(
    string Name,
    string Description,
    int TotalSamples,
    int HumanPassCount,
    int HumanFailCount,
    IReadOnlyList<CalibrationGoldenSampleDto> Samples);

public sealed record CalibrationSampleInput(
    string Input,
    string ExpectedContext,
    string ActualOutput,
    bool HumanPassed,
    string? Code = null,
    string? Category = null,
    string? HumanRationale = null);

public sealed record RunCalibrationCommand(
    string JudgeModel,
    double MinKappaThreshold = 0.70,
    string? DatasetName = null,
    IReadOnlyList<CalibrationSampleInput>? CustomSamples = null);

public sealed record CalibrationSampleResultDto(
    string Code,
    string Category,
    string Input,
    string ExpectedContext,
    string ActualOutput,
    bool HumanPassed,
    bool JudgePassed,
    bool Agreed,
    string Classification, // TP | FP | TN | FN
    string HumanRationale,
    string JudgeReason,
    long LatencyMs,
    int InputTokens,
    int OutputTokens,
    decimal CostUsd);

public sealed record JudgeCalibrationRunSummaryDto(
    Guid Id,
    string DatasetName,
    string JudgeModel,
    double MinKappaThreshold,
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
    string AgreementBand,
    bool IsDegenerateDistribution,
    bool PassedCalibrationGate,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt);

public sealed record JudgeCalibrationRunDto(
    Guid Id,
    string DatasetName,
    string JudgeModel,
    double MinKappaThreshold,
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
    string AgreementBand,
    bool IsDegenerateDistribution,
    bool PassedCalibrationGate,
    string? WarningMessage,
    decimal TotalCostUsd,
    long P95LatencyMs,
    DateTimeOffset CreatedAt,
    IReadOnlyList<CalibrationSampleResultDto> Samples);

public sealed record PagedCalibrationRunsDto(
    IReadOnlyList<JudgeCalibrationRunSummaryDto> Items,
    int TotalCount,
    int Limit,
    int Offset);
