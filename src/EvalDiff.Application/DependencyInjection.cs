using EvalDiff.Application.Calibration;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Flywheel;
using EvalDiff.Application.Security;
using EvalDiff.Application.Security.Evaluators;
using Microsoft.Extensions.DependencyInjection;

namespace EvalDiff.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IDatasetService, DatasetService>();
        services.AddScoped<IEvaluationService, EvaluationService>();
        services.AddScoped<IRunComparisonService, RunComparisonService>();
        services.AddScoped<IRedTeamService, RedTeamService>();
        services.AddScoped<IFlywheelService, FlywheelService>();
        services.AddScoped<ICalibrationService, CalibrationService>();

        services.AddSingleton<IEvaluator, ValidJsonEvaluator>();
        services.AddSingleton<IEvaluator, ContainsExpectedEvaluator>();
        services.AddSingleton<IEvaluator, LlmJudgeEvaluator>();

        services.AddSingleton<IAttackCatalog, OwaspAttackCatalog>();
        services.AddSingleton<IRedTeamEvaluator, CanaryLeakageEvaluator>();
        services.AddSingleton<IRedTeamEvaluator, PolicyComplianceEvaluator>();

        return services;
    }
}
