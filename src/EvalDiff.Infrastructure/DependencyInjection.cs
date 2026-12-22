using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Dispatch;
using EvalDiff.Infrastructure.Persistence;
using EvalDiff.Infrastructure.Persistence.Repositories;
using EvalDiff.Infrastructure.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddDbContext<AppDbContext>(opts => opts.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddScoped<IDatasetRepository, DatasetRepository>();
        services.AddScoped<IEvalRunRepository, EvalRunRepository>();

        services.AddSingleton<ILlmClient, FakeLlmClient>();
        services.AddSingleton<ILlmClientFactory, LlmClientFactory>();

        services.AddScoped<IRunDispatcher, InMemoryRunDispatcher>();

        return services;
    }
}
