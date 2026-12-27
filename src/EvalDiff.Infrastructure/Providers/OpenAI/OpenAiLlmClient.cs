using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EvalDiff.Application.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.OpenAI;

/// <summary>
/// OpenAI Chat Completions provider adapter with structured JSON guard, refusal/content-filter mapping,
/// reasoning-model temperature handling, Polly v8 resilience, and per-model FinOps pricing.
/// </summary>
public sealed partial class OpenAiLlmClient(
    IHttpClientFactory httpClientFactory,
    IOptions<OpenAiOptions> options) : ILlmClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [GeneratedRegex(@"^(?:(?:gpt|chatgpt)-(?!.*\.\.)[a-zA-Z0-9._-]{1,100}|o[1-9]\d*(?:-(?!.*\.\.)[a-zA-Z0-9._-]{1,100})?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AllowedModelRegex();

    [GeneratedRegex(@"^o[1-9]\d*(?:-|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReasoningModelRegex();

    [GeneratedRegex(@"\bjson\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonWordRegex();

    public string ProviderName => "OpenAI";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ApiKey);

    public bool SupportsModel(string modelName) =>
        !string.IsNullOrWhiteSpace(modelName) && AllowedModelRegex().IsMatch(modelName.Trim());

    public ProviderDescriptor GetDescriptor()
    {
        var fallback = new ModelPricing(
            options.Value.FallbackInputPricePerMillionTokensUsd,
            options.Value.FallbackOutputPricePerMillionTokensUsd);

        var gpt4oMini = ModelPricingCatalog.Resolve("gpt-4o-mini", fallback);
        var gpt4o = ModelPricingCatalog.Resolve("gpt-4o", fallback);
        var gpt41Mini = ModelPricingCatalog.Resolve("gpt-4.1-mini", fallback);
        var o4Mini = ModelPricingCatalog.Resolve("o4-mini", fallback);

        return new ProviderDescriptor(
            Id: "openai",
            Name: "OpenAI",
            IsConfigured: IsConfigured,
            AuthMode: "api-key",
            Models:
            [
                new("gpt-4o-mini", "gpt-4o-mini (OpenAI)", gpt4oMini.InputPricePerMillionUsd, gpt4oMini.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("gpt-4.1-mini", "gpt-4.1-mini (OpenAI)", gpt41Mini.InputPricePerMillionUsd, gpt41Mini.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("gpt-4o", "gpt-4o (OpenAI)", gpt4o.InputPricePerMillionUsd, gpt4o.OutputPricePerMillionUsd, RecommendedForJudge: true),
                new("o4-mini", "o4-mini (OpenAI Reasoning)", o4Mini.InputPricePerMillionUsd, o4Mini.OutputPricePerMillionUsd, RecommendedForJudge: false)
            ]);
    }

    public async Task<LlmResponse> CompleteAsync(
        LlmRequest request,
        CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            throw new InvalidOperationException(
                "OpenAI API key is not configured. Set it locally with: " +
                "dotnet user-secrets set \"Providers:OpenAI:ApiKey\" \"<YOUR_KEY>\" --project src/EvalDiff.Api");
        }

        var model = request.Model?.Trim() ?? string.Empty;
        if (!SupportsModel(model))
        {
            throw new ArgumentException($"Unsupported OpenAI model identifier '{model}'.", nameof(request));
        }

        var wantsJson = string.Equals(request.ResponseMimeType, "application/json", StringComparison.OrdinalIgnoreCase);

        var systemPrompt = request.SystemPrompt ?? string.Empty;
        if (wantsJson &&
            !JsonWordRegex().IsMatch(systemPrompt) &&
            !JsonWordRegex().IsMatch(request.UserPrompt))
        {
            // OpenAI rejects response_format=json_object with HTTP 400 unless the word "json" appears in the messages.
            systemPrompt = string.IsNullOrWhiteSpace(systemPrompt)
                ? "Respond strictly in valid JSON."
                : $"{systemPrompt}\nRespond strictly in valid JSON.";
        }

        var isReasoningModel = ReasoningModelRegex().IsMatch(model);
        var messages = new List<OpenAiMessage>(2);
        if (!string.IsNullOrWhiteSpace(systemPrompt))
        {
            messages.Add(new OpenAiMessage(isReasoningModel ? "developer" : "system", systemPrompt));
        }
        messages.Add(new OpenAiMessage("user", request.UserPrompt));

        var payload = new OpenAiChatRequest(
            Model: model,
            Messages: messages,
            Temperature: isReasoningModel ? null : request.Temperature,
            ResponseFormat: wantsJson ? new OpenAiResponseFormat("json_object") : null);

        var baseUrl = cfg.BaseUrl.Trim().TrimEnd('/');
        var endpoint = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? $"{baseUrl}/chat/completions"
            : $"{baseUrl}/v1/chat/completions";

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };
        httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey.Trim());

        if (!string.IsNullOrWhiteSpace(cfg.OrganizationId))
        {
            httpRequest.Headers.Add("OpenAI-Organization", cfg.OrganizationId.Trim());
        }

        if (!string.IsNullOrWhiteSpace(cfg.ProjectId))
        {
            httpRequest.Headers.Add("OpenAI-Project", cfg.ProjectId.Trim());
        }

        var httpClient = httpClientFactory.CreateClient(OpenAiOptions.HttpClientName);
        using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorCode = await ProviderHttpSecurity.ExtractSafeOpenAiErrorCodeAsync(response, cancellationToken);
            throw new HttpRequestException(
                $"OpenAI API request failed with HTTP {(int)response.StatusCode} ({errorCode}).",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<OpenAiChatResponse>(cancellationToken)
            ?? throw new InvalidOperationException("OpenAI API returned an empty response body.");

        var inputTokens = body.Usage?.PromptTokens ?? 0;
        var outputTokens = body.Usage?.CompletionTokens ?? 0;
        var fallback = new ModelPricing(cfg.FallbackInputPricePerMillionTokensUsd, cfg.FallbackOutputPricePerMillionTokensUsd);
        var costUsd = ModelPricingCatalog.CalculateCostUsd(model, inputTokens, outputTokens, fallback);

        var firstChoice = body.Choices?.FirstOrDefault();
        var isContentFiltered = string.Equals(firstChoice?.FinishReason, "content_filter", StringComparison.OrdinalIgnoreCase);
        var hasRefusal = !string.IsNullOrWhiteSpace(firstChoice?.Message?.Refusal);

        if (isContentFiltered || hasRefusal)
        {
            string reason;
            if (isContentFiltered)
            {
                reason = "content_filter";
            }
            else
            {
                var refusalText = firstChoice!.Message!.Refusal!.Trim();
                if (refusalText.Length > 250)
                {
                    refusalText = $"{refusalText[..250]}...";
                }
                reason = $"refusal: {refusalText}";
            }

            return new LlmResponse(
                Text: string.Empty,
                InputTokens: inputTokens,
                OutputTokens: outputTokens,
                CostUsd: costUsd,
                BlockedBySafetyFilter: true,
                BlockReason: reason);
        }

        return new LlmResponse(
            Text: firstChoice?.Message?.Content ?? string.Empty,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            CostUsd: costUsd);
    }
}
