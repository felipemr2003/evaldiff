using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;

namespace EvalDiff.Infrastructure.Providers;

/// <summary>
/// Shared security helpers for LLM provider HTTP adapters:
/// 1) Strict HTTPS endpoint validation rejecting credentials (UserInfo), query strings, and fragments.
/// 2) Sanitized upstream error extraction so raw error bodies (partial API keys, AWS Account IDs / IAM ARNs)
///    are never persisted to PostgreSQL or echoed in exceptions.
/// </summary>
internal static class ProviderHttpSecurity
{
    private const int MaxErrorReadBytes = 4096;

    public static ValidationResult? ValidateHttpsBaseUrl(string? rawUrl, string propertyName, string configKey)
    {
        var trimmed = rawUrl?.Trim() ?? string.Empty;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new ValidationResult(
                $"{configKey} must use an absolute https:// URL to protect API credentials in transit.",
                [propertyName]);
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            return new ValidationResult(
                $"{configKey} must not contain userinfo, query parameters, or URL fragments.",
                [propertyName]);
        }

        return null;
    }

    public static async Task<string> ExtractSafeOpenAiErrorCodeAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var raw = await ReadBoundedBodyAsync(response, cancellationToken);
        if (TryExtractJsonStringProperties(raw, "error", ["code", "type"], out var code))
        {
            return code;
        }

        return response.ReasonPhrase ?? "UpstreamError";
    }

    public static async Task<string> ExtractSafeGeminiErrorCodeAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var raw = await ReadBoundedBodyAsync(response, cancellationToken);
        if (TryExtractJsonStringProperties(raw, "error", ["status"], out var status))
        {
            return status;
        }

        return response.ReasonPhrase ?? "UpstreamError";
    }

    public static string ExtractSafeBedrockErrorCode(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("x-amzn-errortype", out var values))
        {
            var rawType = values.FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(rawType))
            {
                var colonIdx = rawType.IndexOf(':');
                var clean = colonIdx > 0 ? rawType[..colonIdx] : rawType;
                return clean.Length > 80 ? clean[..80] : clean;
            }
        }

        return response.ReasonPhrase ?? "UpstreamError";
    }

    private static async Task<string> ReadBoundedBodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var buffer = new byte[MaxErrorReadBytes];
            var totalRead = 0;
            while (totalRead < MaxErrorReadBytes)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(totalRead, MaxErrorReadBytes - totalRead), cancellationToken);
                if (read == 0) break;
                totalRead += read;
            }

            return totalRead == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, totalRead);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool TryExtractJsonStringProperties(
        string json,
        string rootProperty,
        string[] candidateKeys,
        out string value)
    {
        value = string.Empty;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(rootProperty, out var nested) ||
                nested.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var key in candidateKeys)
            {
                if (nested.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    var text = prop.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        value = text.Length > 80 ? text[..80] : text;
                        return true;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Bounded read or non-JSON error body; fall back to HTTP reason phrase.
        }

        return false;
    }
}
