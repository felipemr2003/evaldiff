using EvalDiff.Core.Evaluators;
using EvalDiff.Core.Interfaces;
using EvalDiff.Core.Services;
using EvalDiff.Infra.Dispatch;
using EvalDiff.Infra.Llm;
using EvalDiff.Infra.Persistence;
using EvalDiff.Infra.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EvalDiff.Infra;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<EvalEngineOptions>()
            .Bind(configuration.GetSection(EvalEngineOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddDbContext<AppDbContext>(opts => opts.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddScoped<IDatasetRepository, DatasetRepository>();
        services.AddScoped<IEvalRunRepository, EvalRunRepository>();

        services.AddSingleton<ILlmClient, FakeLlmClient>();
        services.AddSingleton<ILlmClientFactory, LlmClientFactory>();

        services.AddSingleton<IEvaluator, ValidJsonEvaluator>();
        services.AddSingleton<IEvaluator, ContainsExpectedEvaluator>();

        services.AddScoped<EvaluationEngineService>();
        services.AddScoped<IRunDispatcher, InMemoryRunDispatcher>();

        return services;
    }
}
