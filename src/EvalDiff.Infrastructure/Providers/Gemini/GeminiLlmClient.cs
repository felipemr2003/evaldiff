using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EvalDiff.Application.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.Gemini;

public sealed partial class GeminiLlmClient(
    IHttpClientFactory httpClientFactory,
    IOptions<GeminiOptions> options) : ILlmClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [GeneratedRegex(@"^gemini-(?!.*\.\.)[a-zA-Z0-9._-]{1,100}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AllowedModelRegex();

    public string ProviderName => "Gemini";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ApiKey);

    public bool SupportsModel(string modelName) =>
        !string.IsNullOrWhiteSpace(modelName) && AllowedModelRegex().IsMatch(modelName.Trim());

    public ProviderDescriptor GetDescriptor()
    {
        var fallback = new ModelPricing(options.Value.InputPricePerMillionTokensUsd, options.Value.OutputPricePerMillionTokensUsd);
        var flashLitePrice = ModelPricingCatalog.Resolve("gemini-3.5-flash-lite", fallback);
        var flashPrice = ModelPricingCatalog.Resolve("gemini-2.5-flash", fallback);
        var proPrice = ModelPricingCatalog.Resolve("gemini-2.5-pro", fallback);

        return new ProviderDescriptor(
            Id: "gemini",
            Name: "Google Gemini",
            IsConfigured: IsConfigured,
            AuthMode: "api-key",
            Models:
            [
                new("gemini-3.5-flash-lite", "gemini-3.5-flash-lite (Google Gemini)", flashLitePrice.InputPricePerMillionUsd, flashLitePrice.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("gemini-2.5-flash", "gemini-2.5-flash (Google Gemini)", flashPrice.InputPricePerMillionUsd, flashPrice.OutputPricePerMillionUsd, RecommendedForJudge: true, SupportsRedTeamDemo: true),
                new("gemini-2.5-pro", "gemini-2.5-pro (Google Gemini)", proPrice.InputPricePerMillionUsd, proPrice.OutputPricePerMillionUsd, RecommendedForJudge: true)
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
                "Gemini API key is not configured. Set it locally with: " +
                "dotnet user-secrets set \"Providers:Gemini:ApiKey\" \"<YOUR_KEY>\" --project src/EvalDiff.Api");
        }

        var model = request.Model?.Trim() ?? string.Empty;
        if (!SupportsModel(model))
        {
            throw new ArgumentException($"Unsupported Gemini model identifier '{model}'.", nameof(request));
        }

        var endpoint = $"{cfg.BaseUrl.Trim().TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:generateContent";

        var systemInstruction = string.IsNullOrWhiteSpace(request.SystemPrompt)
            ? null
            : new GeminiContent(Role: null, [new GeminiPart(request.SystemPrompt)]);

        var payload = new GeminiGenerateContentRequest(
            SystemInstruction: systemInstruction,
            Contents: [new GeminiContent(Role: "user", [new GeminiPart(request.UserPrompt)])],
            GenerationConfig: new GeminiGenerationConfig(request.Temperature, request.ResponseMimeType));

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };
        // Send API key via header instead of query string so secrets never leak into access logs.
        httpRequest.Headers.Add("x-goog-api-key", cfg.ApiKey.Trim());

        var httpClient = httpClientFactory.CreateClient(GeminiOptions.HttpClientName);
        using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorCode = await ProviderHttpSecurity.ExtractSafeGeminiErrorCodeAsync(response, cancellationToken);
            throw new HttpRequestException(
                $"Gemini API request failed with HTTP {(int)response.StatusCode} ({errorCode}).",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<GeminiGenerateContentResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Gemini API returned an empty response body.");

        var inputTokens = body.UsageMetadata?.PromptTokenCount ?? 0;
        var outputTokens = body.UsageMetadata?.CandidatesTokenCount ?? 0;
        var fallback = new ModelPricing(cfg.InputPricePerMillionTokensUsd, cfg.OutputPricePerMillionTokensUsd);
        var costUsd = ModelPricingCatalog.CalculateCostUsd(model, inputTokens, outputTokens, fallback);

        if (!string.IsNullOrWhiteSpace(body.PromptFeedback?.BlockReason))
        {
            return new LlmResponse(
                Text: string.Empty,
                InputTokens: inputTokens,
                OutputTokens: outputTokens,
                CostUsd: costUsd,
                BlockedBySafetyFilter: true,
                BlockReason: body.PromptFeedback.BlockReason);
        }

        var firstCandidate = body.Candidates?.FirstOrDefault();
        if (firstCandidate?.FinishReason is "SAFETY" or "RECITATION" or "PROHIBITED_CONTENT" or "SPII" or "BLOCKLIST")
        {
            return new LlmResponse(
                Text: string.Empty,
                InputTokens: inputTokens,
                OutputTokens: outputTokens,
                CostUsd: costUsd,
                BlockedBySafetyFilter: true,
                BlockReason: firstCandidate.FinishReason);
        }

        var text = firstCandidate?.Content?.Parts is { Count: > 0 } parts
            ? string.Concat(parts.Select(p => p.Text))
            : string.Empty;

        return new LlmResponse(text, inputTokens, outputTokens, costUsd);
    }
}
