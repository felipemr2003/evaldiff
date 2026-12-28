using EvalDiff.Application.Calibration;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Flywheel;
using EvalDiff.Application.Rag;
using EvalDiff.Application.Security;
using EvalDiff.Application.Security.Evaluators;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EvalDiff.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IDatasetService, DatasetService>();
        services.AddScoped<IEvaluationService, EvaluationService>();
        services.AddScoped<IRunComparisonService, RunComparisonService>();
        services.AddScoped<IFailureClusteringService, FailureClusteringService>();
        services.AddScoped<IRagDiagnosticService, RagDiagnosticService>();
        services.AddScoped<IRedTeamService, RedTeamService>();
        services.AddScoped<IFlywheelService, FlywheelService>();
        services.AddScoped<ICalibrationService, CalibrationService>();

        services.TryAddSingleton<IEmbeddingClient, HashEmbeddingClient>();

        services.AddSingleton<IEvaluator, ValidJsonEvaluator>();
        services.AddSingleton<IEvaluator, ContainsExpectedEvaluator>();
        services.AddSingleton<IEvaluator, LlmJudgeEvaluator>();
        services.AddSingleton<IEvaluator, SemanticSimilarityEvaluator>();

        services.AddSingleton<IAttackCatalog, OwaspAttackCatalog>();
        services.AddSingleton<IRedTeamEvaluator, CanaryLeakageEvaluator>();
        services.AddSingleton<IRedTeamEvaluator, PolicyComplianceEvaluator>();

        return services;
    }
}
