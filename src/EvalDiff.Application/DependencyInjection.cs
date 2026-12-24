using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using Microsoft.Extensions.DependencyInjection;

namespace EvalDiff.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IDatasetService, DatasetService>();
        services.AddScoped<IEvaluationService, EvaluationService>();
        services.AddScoped<IRunComparisonService, RunComparisonService>();

        services.AddSingleton<IEvaluator, ValidJsonEvaluator>();
        services.AddSingleton<IEvaluator, ContainsExpectedEvaluator>();
        services.AddSingleton<IEvaluator, LlmJudgeEvaluator>();

        return services;
    }
}
