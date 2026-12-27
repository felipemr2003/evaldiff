using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EvalDiff.Application.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.Bedrock;

/// <summary>
/// Amazon Bedrock Converse REST provider adapter supporting dual auth (Bearer API key or IAM SigV4),
/// Bedrock Guardrails safety-block mapping, Polly v8 resilience, and per-model FinOps pricing.
/// </summary>
public sealed partial class BedrockLlmClient(
    IHttpClientFactory httpClientFactory,
    IOptions<BedrockOptions> options) : ILlmClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [GeneratedRegex(
        @"^(?:(?:us|eu|ap|apac|global)\.)?(?:amazon|anthropic|meta|mistral|cohere|ai21|deepseek)\.(?!.*\.\.)[a-z0-9._:-]{2,100}$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AllowedModelRegex();

    public string ProviderName => "Bedrock";
    public bool IsConfigured => options.Value.IsConfigured;

    public bool SupportsModel(string modelName) =>
        !string.IsNullOrWhiteSpace(modelName) && AllowedModelRegex().IsMatch(modelName.Trim());

    public ProviderDescriptor GetDescriptor()
    {
        var cfg = options.Value;
        var fallback = new ModelPricing(cfg.FallbackInputPricePerMillionTokensUsd, cfg.FallbackOutputPricePerMillionTokensUsd);

        var novaMicro = ModelPricingCatalog.Resolve("amazon.nova-micro-v1:0", fallback);
        var novaLite = ModelPricingCatalog.Resolve("amazon.nova-lite-v1:0", fallback);
        var novaPro = ModelPricingCatalog.Resolve("amazon.nova-pro-v1:0", fallback);
        var claudeHaiku = ModelPricingCatalog.Resolve("us.anthropic.claude-3-5-haiku-20241022-v1:0", fallback);
        var claudeSonnet = ModelPricingCatalog.Resolve("us.anthropic.claude-3-5-sonnet-20241022-v2:0", fallback);

        return new ProviderDescriptor(
            Id: "bedrock",
            Name: $"Amazon Bedrock ({cfg.Region})",
            IsConfigured: IsConfigured,
            AuthMode: cfg.AuthMode,
            Models:
            [
                new("amazon.nova-micro-v1:0", "Amazon Nova Micro (Bedrock)", novaMicro.InputPricePerMillionUsd, novaMicro.OutputPricePerMillionUsd, RecommendedForJudge: false, SupportsRedTeamDemo: true),
                new("amazon.nova-lite-v1:0", "Amazon Nova Lite (Bedrock)", novaLite.InputPricePerMillionUsd, novaLite.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("amazon.nova-pro-v1:0", "Amazon Nova Pro (Bedrock)", novaPro.InputPricePerMillionUsd, novaPro.OutputPricePerMillionUsd, RecommendedForJudge: true),
                new("us.anthropic.claude-3-5-haiku-20241022-v1:0", "Claude 3.5 Haiku (Bedrock)", claudeHaiku.InputPricePerMillionUsd, claudeHaiku.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("us.anthropic.claude-3-5-sonnet-20241022-v2:0", "Claude 3.5 Sonnet (Bedrock)", claudeSonnet.InputPricePerMillionUsd, claudeSonnet.OutputPricePerMillionUsd, RecommendedForJudge: true)
            ]);
    }

    public async Task<LlmResponse> CompleteAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        if (!cfg.IsConfigured)
        {
            throw new InvalidOperationException(
                "Amazon Bedrock credentials are not configured. Set Providers:Bedrock:BearerToken or " +
                "Providers:Bedrock:AccessKeyId + Providers:Bedrock:SecretAccessKey via dotnet user-secrets.");
        }

        var model = request.Model?.Trim() ?? string.Empty;
        if (!SupportsModel(model))
        {
            throw new ArgumentException($"Unsupported Amazon Bedrock model identifier '{model}'.", nameof(request));
        }

        var endpoint = $"{cfg.ResolveBaseUrl()}/model/{Uri.EscapeDataString(model)}/converse";

        var systemPrompt = request.SystemPrompt ?? string.Empty;
        if (string.Equals(request.ResponseMimeType, "application/json", StringComparison.OrdinalIgnoreCase) &&
            !systemPrompt.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            systemPrompt = string.IsNullOrWhiteSpace(systemPrompt)
                ? "Return ONLY raw valid JSON with no markdown fences."
                : $"{systemPrompt}\nReturn ONLY raw valid JSON with no markdown fences.";
        }

        IReadOnlyList<BedrockSystemBlock>? systemBlocks = string.IsNullOrWhiteSpace(systemPrompt)
            ? null
            : [new BedrockSystemBlock(systemPrompt)];

        BedrockGuardrailConfig? guardrailConfig =
            !string.IsNullOrWhiteSpace(cfg.GuardrailId) && !string.IsNullOrWhiteSpace(cfg.GuardrailVersion)
                ? new BedrockGuardrailConfig(cfg.GuardrailId.Trim(), cfg.GuardrailVersion.Trim())
                : null;

        var payload = new BedrockConverseRequest(
            System: systemBlocks,
            Messages: [new BedrockMessage("user", [new BedrockContentBlock(request.UserPrompt)])],
            InferenceConfig: new BedrockInferenceConfig(request.Temperature),
            GuardrailConfig: guardrailConfig);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };

        if (cfg.UseBearerAuth)
        {
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.BearerToken.Trim());
        }

        var httpClient = httpClientFactory.CreateClient(BedrockOptions.HttpClientName);
        using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorCode = ProviderHttpSecurity.ExtractSafeBedrockErrorCode(response);
            throw new HttpRequestException(
                $"Amazon Bedrock API request failed with HTTP {(int)response.StatusCode} ({errorCode}).",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<BedrockConverseResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Amazon Bedrock API returned an empty response body.");

        var inputTokens = body.Usage?.InputTokens ?? 0;
        var outputTokens = body.Usage?.OutputTokens ?? 0;
        var fallback = new ModelPricing(cfg.FallbackInputPricePerMillionTokensUsd, cfg.FallbackOutputPricePerMillionTokensUsd);
        var costUsd = ModelPricingCatalog.CalculateCostUsd(model, inputTokens, outputTokens, fallback);

        if (body.StopReason is "guardrail_intervened" or "content_filtered")
        {
            return new LlmResponse(
                Text: string.Empty,
                InputTokens: inputTokens,
                OutputTokens: outputTokens,
                CostUsd: costUsd,
                BlockedBySafetyFilter: true,
                BlockReason: body.StopReason);
        }

        var text = body.Output?.Message?.Content is { Count: > 0 } blocks
            ? string.Concat(blocks.Select(b => b.Text))
            : string.Empty;

        return new LlmResponse(text, inputTokens, outputTokens, costUsd);
    }
}
