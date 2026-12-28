using EvalDiff.Application.Calibration;
using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Application.Datasets;
using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Evaluations;
using EvalDiff.Application.Evaluations.Evaluators;
using EvalDiff.Application.Providers;
using EvalDiff.Application.Security;
using EvalDiff.Application.Telemetry;
using EvalDiff.Infrastructure.Dispatch;
using EvalDiff.Infrastructure.Embeddings;
using EvalDiff.Infrastructure.Persistence;
using EvalDiff.Infrastructure.Persistence.Repositories;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.Bedrock;
using EvalDiff.Infrastructure.Providers.Gemini;
using EvalDiff.Infrastructure.Providers.OpenAI;
using EvalDiff.Infrastructure.Providers.RateLimiting;
using EvalDiff.Infrastructure.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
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

        services.AddOptions<SemanticSimilarityOptions>()
            .Bind(configuration.GetSection(SemanticSimilarityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<EmbeddingOptions>()
            .Bind(configuration.GetSection(EmbeddingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<LlmRateLimitOptions>()
            .Bind(configuration.GetSection(LlmRateLimitOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<GeminiOptions>()
            .Bind(configuration.GetSection(GeminiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<OpenAiOptions>()
            .Bind(configuration.GetSection(OpenAiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<BedrockOptions>()
            .Bind(configuration.GetSection(BedrockOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddDbContext<AppDbContext>(opts => opts.UseNpgsql(connectionString));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddScoped<IDatasetRepository, DatasetRepository>();
        services.AddScoped<IEvalRunRepository, EvalRunRepository>();
        services.AddScoped<IRedTeamRunRepository, RedTeamRunRepository>();
        services.AddScoped<IJudgeCalibrationRunRepository, JudgeCalibrationRunRepository>();

        // OpenTelemetry GenAI Semantic Conventions + live ring-buffer collector (eagerly activated via GenAiTelemetry)
        services.AddSingleton<IGenAiTelemetryCollector, GenAiTelemetryCollector>();
        services.AddSingleton<GenAiTelemetry>();

        // Per-provider Dual Token-Bucket Rate Limiter (RPM + TPM)
        services.AddSingleton<ILlmRateLimiter, TokenBucketLlmRateLimiter>();

        services.AddTransient<AwsSigV4DelegatingHandler>();

        var geminiTimeout = ClampTimeout(configuration.GetValue<int?>($"{GeminiOptions.SectionName}:AttemptTimeoutSeconds"));
        var openAiTimeout = ClampTimeout(configuration.GetValue<int?>($"{OpenAiOptions.SectionName}:AttemptTimeoutSeconds"));
        var bedrockTimeout = ClampTimeout(configuration.GetValue<int?>($"{BedrockOptions.SectionName}:AttemptTimeoutSeconds"));

        AddLlmHttpClient(services, GeminiOptions.HttpClientName, geminiTimeout);
        AddLlmHttpClient(services, OpenAiOptions.HttpClientName, openAiTimeout);
        // Chain AwsSigV4DelegatingHandler AFTER Polly so every retry gets a freshly signed X-Amz-Date header
        AddLlmHttpClient(services, BedrockOptions.HttpClientName, bedrockTimeout)
            .AddHttpMessageHandler<AwsSigV4DelegatingHandler>();

        services.AddSingleton<ILlmClient, FakeLlmClient>();
        services.AddSingleton<ILlmClient, GeminiLlmClient>();
        services.AddSingleton<ILlmClient, OpenAiLlmClient>();
        services.AddSingleton<ILlmClient, BedrockLlmClient>();
        services.AddSingleton<ILlmClientFactory, LlmClientFactory>();

        // Pluggable Embedding provider (LocalHash $0 default; switches to Gemini text-embedding-004 when opted in + key configured)
        services.AddSingleton<HashEmbeddingClient>();
        services.AddSingleton<GeminiEmbeddingClient>();
        services.AddSingleton<IEmbeddingClient>(sp =>
        {
            var embOpts = sp.GetRequiredService<IOptions<EmbeddingOptions>>().Value;
            var gemOpts = sp.GetRequiredService<IOptions<GeminiOptions>>().Value;
            return string.Equals(embOpts.Provider, "Gemini", StringComparison.OrdinalIgnoreCase) &&
                   !string.IsNullOrWhiteSpace(gemOpts.ApiKey)
                ? sp.GetRequiredService<GeminiEmbeddingClient>()
                : sp.GetRequiredService<HashEmbeddingClient>();
        });

        // Pluggable async worker queue + cancellation registry + hosted worker
        services.AddSingleton<IEvalJobQueue, ChannelEvalJobQueue>();
        services.AddSingleton<IEvalRunCancellationRegistry, EvalRunCancellationRegistry>();
        services.AddHostedService<EvalRunBackgroundWorker>();

        services.AddScoped<InMemoryRunDispatcher>();
        services.AddScoped<QueuedRunDispatcher>();
        services.AddScoped<IRunDispatcher>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<EvalEngineOptions>>().Value;
            return opts.ExecutionMode == EvalExecutionMode.Async
                ? sp.GetRequiredService<QueuedRunDispatcher>()
                : sp.GetRequiredService<InMemoryRunDispatcher>();
        });

        return services;
    }

    private static int ClampTimeout(int? configured) =>
        Math.Clamp(configured ?? 30, 1, 300);

    private static IHttpClientBuilder AddLlmHttpClient(
        IServiceCollection services,
        string clientName,
        int attemptTimeoutSeconds)
    {
        var builder = services.AddHttpClient(clientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                // Prevent custom API key headers (x-goog-api-key, Authorization) from leaking on cross-host redirects.
                AllowAutoRedirect = false
            });
        builder.AddStandardResilienceHandler(resilience =>
        {
            resilience.Retry.MaxRetryAttempts = 2; // 3 total attempts
            resilience.Retry.BackoffType = DelayBackoffType.Exponential;
            resilience.Retry.UseJitter = true;
            resilience.Retry.ShouldRetryAfterHeader = true;
            resilience.AttemptTimeout.Timeout = TimeSpan.FromSeconds(attemptTimeoutSeconds);
            resilience.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(attemptTimeoutSeconds * 2);
            resilience.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds((attemptTimeoutSeconds * 3) + 15);
        });
        return builder;
    }
}
