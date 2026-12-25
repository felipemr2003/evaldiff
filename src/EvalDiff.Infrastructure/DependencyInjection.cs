using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Providers;
using EvalDiff.Application.Security;
using EvalDiff.Infrastructure.Dispatch;
using EvalDiff.Infrastructure.Persistence;
using EvalDiff.Infrastructure.Persistence.Repositories;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.Gemini;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace EvalDiff.Infrastructure;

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

        services.AddOptions<LlmJudgeOptions>()
            .Bind(configuration.GetSection(LlmJudgeOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<GeminiOptions>()
            .Bind(configuration.GetSection(GeminiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddDbContext<AppDbContext>(opts => opts.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddScoped<IDatasetRepository, DatasetRepository>();
        services.AddScoped<IEvalRunRepository, EvalRunRepository>();
        services.AddScoped<IRedTeamRunRepository, RedTeamRunRepository>();

        var geminiTimeout = configuration.GetValue<int?>($"{GeminiOptions.SectionName}:AttemptTimeoutSeconds") ?? 30;
        services.AddHttpClient(GeminiOptions.HttpClientName)
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.Retry.MaxRetryAttempts = 3;
                resilience.Retry.BackoffType = DelayBackoffType.Exponential;
                resilience.Retry.UseJitter = true;
                resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(geminiTimeout);
                resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(geminiTimeout * 2);
                resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(geminiTimeout * 3);
            });

        services.AddSingleton<ILlmClient, FakeLlmClient>();
        services.AddSingleton<ILlmClient, GeminiLlmClient>();
        services.AddSingleton<ILlmClientFactory, LlmClientFactory>();

        services.AddScoped<IRunDispatcher, InMemoryRunDispatcher>();

        return services;
    }
}
