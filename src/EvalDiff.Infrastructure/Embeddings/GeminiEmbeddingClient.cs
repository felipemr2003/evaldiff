using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EvalDiff.Application.Embeddings;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.Gemini;
using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Embeddings;

/// <summary>
/// Google Gemini Embedding API adapter (text-embedding-004) reusing the Polly v8 Gemini HttpClient,
/// header-based x-goog-api-key authentication, Dual Token-Bucket rate limiting, :batchEmbedContents batching,
/// and sanitized error handling.
/// </summary>
public sealed partial class GeminiEmbeddingClient(
    IHttpClientFactory httpClientFactory,
    IOptions<GeminiOptions> geminiOptions,
    IOptions<EmbeddingOptions> embeddingOptions,
    ILlmRateLimiter? rateLimiter = null) : IEmbeddingClient
{
    private const int MaxBatchSize = 100;

    [GeneratedRegex(@"^(?:text-embedding|gemini-embedding)-(?!.*\.\.)[a-zA-Z0-9._-]{1,64}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AllowedEmbeddingModelRegex();

    public string ProviderName => $"Gemini:{ResolveModel()}";
    public int Dimensions => Math.Clamp(embeddingOptions.Value.Dimensions, 32, 3072);

    public async Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var (cfg, model) = ValidateConfiguration();
        var estimatedTokens = Math.Max(1, (text?.Length ?? 0) / 4);
        if (rateLimiter is not null)
        {
            await rateLimiter.AcquireAsync("gemini", estimatedTokens, cancellationToken);
        }

        var endpoint = $"{cfg.BaseUrl.Trim().TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:embedContent";
        var payload = new GeminiEmbedRequest(
            Content: new GeminiEmbedContent([new GeminiEmbedPart(text ?? string.Empty)]),
            OutputDimensionality: Dimensions);

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload)
        };
        httpRequest.Headers.Add("x-goog-api-key", cfg.ApiKey.Trim());

        var httpClient = httpClientFactory.CreateClient(GeminiOptions.HttpClientName);
        using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var errorCode = await ProviderHttpSecurity.ExtractSafeGeminiErrorCodeAsync(response, cancellationToken);
            throw new HttpRequestException(
                $"Gemini Embedding API request failed with HTTP {(int)response.StatusCode} ({errorCode}).",
                inner: null,
                statusCode: response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<GeminiEmbedResponse>(cancellationToken);
        var values = body?.Embedding?.Values;
        if (values is null || values.Length == 0)
        {
            throw new InvalidOperationException("Gemini Embedding API returned an empty embedding vector.");
        }

        return VectorMath.L2Normalize(values);
    }

    public async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        if (texts.Count == 1)
        {
            return [await EmbedAsync(texts[0], cancellationToken)];
        }

        var (cfg, model) = ValidateConfiguration();
        var endpoint = $"{cfg.BaseUrl.Trim().TrimEnd('/')}/models/{Uri.EscapeDataString(model)}:batchEmbedContents";
        var modelResource = $"models/{model}";
        var results = new List<float[]>(texts.Count);

        for (var offset = 0; offset < texts.Count; offset += MaxBatchSize)
        {
            var count = Math.Min(MaxBatchSize, texts.Count - offset);
            var batchItems = new List<GeminiBatchEmbedItem>(count);
            var estimatedTokens = 0;
            for (var i = 0; i < count; i++)
            {
                var itemText = texts[offset + i] ?? string.Empty;
                estimatedTokens += Math.Max(1, itemText.Length / 4);
                batchItems.Add(new GeminiBatchEmbedItem(
                    Model: modelResource,
                    Content: new GeminiEmbedContent([new GeminiEmbedPart(itemText)]),
                    OutputDimensionality: Dimensions));
            }

            if (rateLimiter is not null)
            {
                await rateLimiter.AcquireAsync("gemini", Math.Max(1, estimatedTokens), cancellationToken);
            }

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = JsonContent.Create(new GeminiBatchEmbedRequest(batchItems))
            };
            httpRequest.Headers.Add("x-goog-api-key", cfg.ApiKey.Trim());

            var httpClient = httpClientFactory.CreateClient(GeminiOptions.HttpClientName);
            using var response = await httpClient.SendAsync(httpRequest, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorCode = await ProviderHttpSecurity.ExtractSafeGeminiErrorCodeAsync(response, cancellationToken);
                throw new HttpRequestException(
                    $"Gemini Batch Embedding API request failed with HTTP {(int)response.StatusCode} ({errorCode}).",
                    inner: null,
                    statusCode: response.StatusCode);
            }

            var body = await response.Content.ReadFromJsonAsync<GeminiBatchEmbedResponse>(cancellationToken);
            if (body?.Embeddings is null || body.Embeddings.Count != count)
            {
                throw new InvalidOperationException(
                    $"Gemini Batch Embedding API returned {body?.Embeddings?.Count ?? 0} vectors for {count} inputs.");
            }

            foreach (var emb in body.Embeddings)
            {
                if (emb?.Values is null || emb.Values.Length == 0)
                {
                    throw new InvalidOperationException("Gemini Batch Embedding API returned an empty embedding vector.");
                }
                results.Add(VectorMath.L2Normalize(emb.Values));
            }
        }

        return results;
    }

    private (GeminiOptions Config, string Model) ValidateConfiguration()
    {
        var cfg = geminiOptions.Value;
        if (string.IsNullOrWhiteSpace(cfg.ApiKey))
        {
            throw new InvalidOperationException("Gemini API key is not configured for GeminiEmbeddingClient.");
        }

        var model = ResolveModel();
        if (!AllowedEmbeddingModelRegex().IsMatch(model))
        {
            throw new ArgumentException($"Unsupported Gemini embedding model '{model}'.");
        }

        return (cfg, model);
    }

    private string ResolveModel() =>
        string.IsNullOrWhiteSpace(embeddingOptions.Value.GeminiModel)
            ? "text-embedding-004"
            : embeddingOptions.Value.GeminiModel.Trim();

    private sealed record GeminiEmbedPart([property: JsonPropertyName("text")] string Text);
    private sealed record GeminiEmbedContent([property: JsonPropertyName("parts")] IReadOnlyList<GeminiEmbedPart> Parts);
    private sealed record GeminiEmbedRequest(
        [property: JsonPropertyName("content")] GeminiEmbedContent Content,
        [property: JsonPropertyName("outputDimensionality")] int OutputDimensionality);
    private sealed record GeminiBatchEmbedItem(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("content")] GeminiEmbedContent Content,
        [property: JsonPropertyName("outputDimensionality")] int OutputDimensionality);
    private sealed record GeminiBatchEmbedRequest([property: JsonPropertyName("requests")] IReadOnlyList<GeminiBatchEmbedItem> Requests);
    private sealed record GeminiEmbeddingValues([property: JsonPropertyName("values")] float[]? Values);
    private sealed record GeminiEmbedResponse([property: JsonPropertyName("embedding")] GeminiEmbeddingValues? Embedding);
    private sealed record GeminiBatchEmbedResponse([property: JsonPropertyName("embeddings")] IReadOnlyList<GeminiEmbeddingValues>? Embeddings);
}
