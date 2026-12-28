using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using EvalDiff.Application.Embeddings;
using EvalDiff.Domain.Datasets;
using Microsoft.Extensions.Options;

namespace EvalDiff.Application.Evaluations.Evaluators;

public sealed class SemanticSimilarityOptions
{
    public const string SectionName = "EvalEngine:SemanticSimilarity";

    /// <summary>
    /// Disabled globally by default so deterministic Fake CI suites remain unaffected unless explicitly opted in.
    /// </summary>
    public bool Enabled { get; set; }

    [Range(0.0, 1.0)]
    public double MinSimilarity { get; set; } = 0.55;
}

/// <summary>
/// Vector-based semantic assertion evaluator computing cosine similarity between the model's unwrapped answer
/// and TestCase.ExpectedContext via IEmbeddingClient (LocalHash $0 or Gemini embeddings).
/// </summary>
public sealed class SemanticSimilarityEvaluator(
    IEmbeddingClient embeddingClient,
    IOptions<SemanticSimilarityOptions>? options = null) : IEvaluator
{
    private readonly SemanticSimilarityOptions _options = options?.Value ?? new SemanticSimilarityOptions();

    public string Name => "SemanticSimilarity";

    public bool CanEvaluate(TestCase testCase) =>
        _options.Enabled && !string.IsNullOrWhiteSpace(testCase.ExpectedContext);

    public Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        CancellationToken cancellationToken = default) =>
        EvaluateAsync(testCase, actualOutput, context: null, cancellationToken);

    public async Task<EvalVerdict> EvaluateAsync(
        TestCase testCase,
        string actualOutput,
        EvaluationContext? context,
        CancellationToken cancellationToken = default)
    {
        var rawThreshold = context?.SemanticSimilarityThreshold ?? _options.MinSimilarity;
        var threshold = double.IsFinite(rawThreshold) ? Math.Clamp(rawThreshold, 0.0, 1.0) : _options.MinSimilarity;
        var reference = testCase.ExpectedContext?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reference))
        {
            return new EvalVerdict(Name, true, "Skipped semantic similarity: ExpectedContext is empty.");
        }

        var candidateText = UnwrapJsonAnswer(actualOutput);
        if (string.IsNullOrWhiteSpace(candidateText))
        {
            return new EvalVerdict(Name, false, "Semantic similarity failed: actual output is empty.");
        }

        IReadOnlyList<float[]> vectors;
        try
        {
            vectors = await embeddingClient.EmbedBatchAsync([reference, candidateText], cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            return new EvalVerdict(Name, false, $"Semantic similarity embedding provider failed: {ex.Message}");
        }

        var similarity = Math.Round(Math.Max(0.0, VectorMath.CosineSimilarity(vectors[0], vectors[1])), 4);
        var passed = similarity >= threshold;

        var reason = passed
            ? $"Cosine similarity {similarity:F3} >= {threshold:F2} ({embeddingClient.ProviderName}, {embeddingClient.Dimensions}d)."
            : $"Cosine similarity {similarity:F3} below threshold {threshold:F2} ({embeddingClient.ProviderName}, {embeddingClient.Dimensions}d).";

        return new EvalVerdict(Name, passed, reason);
    }

    internal static string UnwrapJsonAnswer(string? rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return string.Empty;
        }

        var trimmed = rawOutput.Trim();
        if (!trimmed.StartsWith('{'))
        {
            return trimmed;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                string[] candidateFields = ["answer", "text", "response", "content"];
                foreach (var field in candidateFields)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (string.Equals(prop.Name, field, StringComparison.OrdinalIgnoreCase) &&
                            prop.Value.ValueKind == JsonValueKind.String)
                        {
                            var val = prop.Value.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(val))
                            {
                                return val;
                            }
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON or malformed JSON; embed raw string directly.
        }

        return trimmed;
    }
}
