using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace EvalDiff.Application.Embeddings;

public interface IEmbeddingClient
{
    string ProviderName { get; }
    int Dimensions { get; }
    Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default);

    async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken = default)
    {
        var results = new float[texts.Count][];
        for (var i = 0; i < texts.Count; i++)
        {
            results[i] = await EmbedAsync(texts[i], cancellationToken);
        }
        return results;
    }
}

public sealed class EmbeddingOptions : IValidatableObject
{
    public const string SectionName = "Embeddings";

    /// <summary>
    /// Embedding backend: "LocalHash" (deterministic $0 default) or "Gemini" (text-embedding-004 when API key configured).
    /// </summary>
    public string Provider { get; set; } = "LocalHash";

    [Range(32, 3072)]
    public int Dimensions { get; set; } = 512;

    public string GeminiModel { get; set; } = "text-embedding-004";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.Equals(Provider, "LocalHash", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"Unsupported Embeddings:Provider '{Provider}'. Allowed values: LocalHash, Gemini.",
                [nameof(Provider)]);
        }
    }
}

/// <summary>
/// Pure, zero-dependency vector operations for cosine similarity, L2 normalization, and centroid computation.
/// </summary>
public static class VectorMath
{
    public static float[] L2Normalize(ReadOnlySpan<float> vector)
    {
        var result = new float[vector.Length];
        double sumSquares = 0.0;
        for (var i = 0; i < vector.Length; i++)
        {
            var v = vector[i];
            if (!float.IsFinite(v))
            {
                return new float[vector.Length];
            }
            sumSquares += (double)v * v;
        }

        if (!double.IsFinite(sumSquares) || sumSquares <= 1e-12)
        {
            return result;
        }

        var invNorm = (float)(1.0 / Math.Sqrt(sumSquares));
        for (var i = 0; i < vector.Length; i++)
        {
            result[i] = vector[i] * invNorm;
        }

        return result;
    }

    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            return 0.0;
        }

        double dot = 0.0;
        double normA = 0.0;
        double normB = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            double va = a[i];
            double vb = b[i];
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }

        if (normA <= 1e-12 || normB <= 1e-12)
        {
            return 0.0;
        }

        var sim = dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
        return double.IsFinite(sim) ? Math.Clamp(sim, -1.0, 1.0) : 0.0;
    }

    public static float[] ComputeNormalizedCentroid(IReadOnlyList<float[]> vectors)
    {
        if (vectors.Count == 0)
        {
            return [];
        }

        var firstValid = vectors.FirstOrDefault(v => v is { Length: > 0 });
        if (firstValid is null)
        {
            return [];
        }

        var dims = firstValid.Length;
        var acc = new double[dims];
        var validCount = 0;
        foreach (var v in vectors)
        {
            if (v is null || v.Length != dims) continue;
            validCount++;
            for (var i = 0; i < dims; i++)
            {
                acc[i] += v[i];
            }
        }

        if (validCount == 0)
        {
            return [];
        }

        var result = new float[dims];
        for (var i = 0; i < dims; i++)
        {
            result[i] = (float)(acc[i] / validCount);
        }

        return L2Normalize(result);
    }
}

/// <summary>
/// Deterministic zero-cost ($0) embedding client using FNV-1a 64-bit signed feature hashing across
/// normalized word unigrams, word bigrams, and word-bounded character 3-grams (typo &amp; paraphrase resilient).
/// Never uses randomized string.GetHashCode().
/// </summary>
public sealed partial class HashEmbeddingClient : IEmbeddingClient
{
    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    private readonly int _dimensions;

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    public HashEmbeddingClient(IOptions<EmbeddingOptions>? options = null)
    {
        _dimensions = Math.Clamp(options?.Value.Dimensions ?? 512, 32, 3072);
    }

    public string ProviderName => "LocalHash";
    public int Dimensions => _dimensions;

    public Task<float[]> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vector = new float[_dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult(vector);
        }

        var tokens = ExtractNormalizedTokens(text);
        if (tokens.Count == 0)
        {
            return Task.FromResult(vector);
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            AddSignedFeature(vector, $"w:{token}", 2.0f);

            // Word bigrams capture short semantic phrases (e.g., "24 hours", "security deposit")
            if (i + 1 < tokens.Count)
            {
                AddSignedFeature(vector, $"b:{token}_{tokens[i + 1]}", 1.5f);
            }

            // Word-bounded character 3-grams capture typos, plurals, and morphological variants
            if (token.Length >= 3)
            {
                var padded = $"#{token}#";
                for (var j = 0; j <= padded.Length - 3; j++)
                {
                    AddSignedFeature(vector, $"c:{padded.AsSpan(j, 3)}", 1.0f);
                }
            }
        }

        return Task.FromResult(VectorMath.L2Normalize(vector));
    }

    internal static List<string> ExtractNormalizedTokens(string text)
    {
        var normalized = RemoveDiacritics(text.ToLowerInvariant());
        var matches = TokenRegex().Matches(normalized);
        var result = new List<string>(matches.Count);
        foreach (Match match in matches)
        {
            var stem = LightweightStem(match.Value);
            if (stem.Length >= 2 || char.IsDigit(stem[0]))
            {
                result.Add(stem);
            }
        }
        return result;
    }

    private static string LightweightStem(string token)
    {
        if (token.Length > 5 && token.EndsWith("ing", StringComparison.Ordinal))
            return token[..^3];
        if (token.Length > 4 && token.EndsWith("ed", StringComparison.Ordinal))
            return token[..^2];
        if (token.Length > 4 && token.EndsWith("es", StringComparison.Ordinal))
            return token[..^2];
        if (token.Length > 3 && token.EndsWith('s') && !token.EndsWith("ss", StringComparison.Ordinal))
            return token[..^1];
        return token;
    }

    private static string RemoveDiacritics(string input)
    {
        var decomposed = input.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private void AddSignedFeature(float[] vector, string feature, float weight)
    {
        var hash = ComputeFnv1a64(feature);
        var bucket = (int)(hash % (ulong)_dimensions);
        var sign = (hash & (1UL << 63)) != 0 ? 1.0f : -1.0f;
        vector[bucket] += sign * weight;
    }

    private static ulong ComputeFnv1a64(ReadOnlySpan<char> value)
    {
        var hash = FnvOffsetBasis;
        var maxByteCount = Encoding.UTF8.GetMaxByteCount(value.Length);
        if (maxByteCount <= 256)
        {
            Span<byte> buffer = stackalloc byte[maxByteCount];
            var written = Encoding.UTF8.GetBytes(value, buffer);
            for (var i = 0; i < written; i++)
            {
                hash ^= buffer[i];
                hash *= FnvPrime;
            }
            return hash;
        }

        foreach (var b in Encoding.UTF8.GetBytes(value.ToString()))
        {
            hash ^= b;
            hash *= FnvPrime;
        }
        return hash;
    }
}
