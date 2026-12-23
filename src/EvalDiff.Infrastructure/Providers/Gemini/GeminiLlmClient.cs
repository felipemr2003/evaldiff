using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using EvalDiff.Application.Providers;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.Gemini;

public sealed class GeminiLlmClient(
    IHttpClientFactory httpClientFactory,
    IOptions<GeminiOptions> options) : ILlmClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string ProviderName => "Gemini";

    public bool SupportsModel(string modelName) =>
        modelName.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase);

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

        var endpoint = $"{cfg.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(request.Model)}:generateContent";

        var systemInstruction = string.IsNullOrWhiteSpace(request.SystemPrompt)
            ? null
            : new GeminiContent(Role: null, [new GeminiPart(request.SystemPrompt)]);

        var payload = new GeminiGenerateContentRequest(
            SystemInstruction: systemInstruction,
            Contents: [new GeminiContent(Role: "user", [new GeminiPart(request.UserPrompt)])],
            GenerationConfig: new GeminiGenerationConfig(request.Temperature));

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload, options: SerializerOptions)
        };
        // Send API key via header instead of query string so secrets never leak into access logs.
        httpRequest.Headers.Add("x-goog-api-key", cfg.ApiKey);

        var httpClient = httpClientFactory.CreateClient(GeminiOptions.HttpClientName);
        using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var snippet = errorBody.Length > 300 ? errorBody[..300] : errorBody;
            throw new HttpRequestException(
                $"Gemini API request failed with HTTP {(int)response.StatusCode} ({response.ReasonPhrase}): {snippet}",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<GeminiGenerateContentResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Gemini API returned an empty response body.");

        var text = body.Candidates?
            .FirstOrDefault()?
            .Content?
            .Parts?
            .Select(p => p.Text)
            .Aggregate(string.Empty, (acc, part) => acc + part)
            ?? string.Empty;

        var inputTokens = body.UsageMetadata?.PromptTokenCount ?? 0;
        var outputTokens = body.UsageMetadata?.CandidatesTokenCount ?? 0;
        var costUsd = cfg.CalculateCostUsd(inputTokens, outputTokens);

        return new LlmResponse(text, inputTokens, outputTokens, costUsd);
    }
}
