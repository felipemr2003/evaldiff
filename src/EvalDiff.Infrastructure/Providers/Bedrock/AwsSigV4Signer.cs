using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EvalDiff.Infrastructure.Providers.Bedrock;

/// <summary>
/// Pure .NET 10 AWS Signature Version 4 (AWS4-HMAC-SHA256) request signer for Amazon Bedrock Runtime.
/// Properly double-encodes non-S3 canonical URI segments (e.g., ':' -> %3A in HTTP path -> %253A in Canonical URI).
/// </summary>
public static class AwsSigV4Signer
{
    public const string ServiceName = "bedrock";

    public static async Task SignAsync(
        HttpRequestMessage request,
        string region,
        string accessKeyId,
        string secretAccessKey,
        string? sessionToken = null,
        DateTimeOffset? timestampOverride = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is null)
        {
            throw new InvalidOperationException("Cannot sign an HttpRequestMessage without a RequestUri.");
        }

        var now = (timestampOverride ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var amzDate = now.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        var payloadBytes = request.Content is not null
            ? await request.Content.ReadAsByteArrayAsync(cancellationToken)
            : [];
        var payloadHash = Sha256Hex(payloadBytes);

        var host = request.RequestUri.IsDefaultPort
            ? request.RequestUri.Host
            : $"{request.RequestUri.Host}:{request.RequestUri.Port}";

        // Strip previous signing headers so Polly retries always produce a fresh, clean signature
        request.Headers.Remove("Authorization");
        request.Headers.Remove("X-Amz-Date");
        request.Headers.Remove("X-Amz-Content-Sha256");
        request.Headers.Remove("X-Amz-Security-Token");

        request.Headers.Host = host;
        request.Headers.TryAddWithoutValidation("X-Amz-Date", amzDate);
        request.Headers.TryAddWithoutValidation("X-Amz-Content-Sha256", payloadHash);

        var canonicalHeadersMap = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = host,
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = amzDate
        };

        var contentType = request.Content?.Headers.ContentType?.ToString();
        if (!string.IsNullOrWhiteSpace(contentType))
        {
            canonicalHeadersMap["content-type"] = contentType.Trim();
        }

        if (!string.IsNullOrWhiteSpace(sessionToken))
        {
            var trimmedToken = sessionToken.Trim();
            request.Headers.TryAddWithoutValidation("X-Amz-Security-Token", trimmedToken);
            canonicalHeadersMap["x-amz-security-token"] = trimmedToken;
        }

        var canonicalUri = BuildCanonicalUri(request.RequestUri.AbsolutePath);
        var canonicalQueryString = BuildCanonicalQueryString(request.RequestUri.Query);

        var canonicalHeaders = new StringBuilder();
        foreach (var (key, value) in canonicalHeadersMap)
        {
            canonicalHeaders.Append(key).Append(':').Append(value.Trim()).Append('\n');
        }

        var signedHeaders = string.Join(';', canonicalHeadersMap.Keys);

        var canonicalRequest = string.Join('\n',
            request.Method.Method.ToUpperInvariant(),
            canonicalUri,
            canonicalQueryString,
            canonicalHeaders.ToString(),
            signedHeaders,
            payloadHash);

        var credentialScope = $"{dateStamp}/{region}/{ServiceName}/aws4_request";
        var stringToSign = string.Join('\n',
            "AWS4-HMAC-SHA256",
            amzDate,
            credentialScope,
            Sha256Hex(Encoding.UTF8.GetBytes(canonicalRequest)));

        var signingKey = DeriveSigningKey(secretAccessKey, dateStamp, region, ServiceName);
        var signature = Convert.ToHexString(HmacSha256(signingKey, stringToSign)).ToLowerInvariant();

        var authorization =
            $"AWS4-HMAC-SHA256 Credential={accessKeyId.Trim()}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";
        request.Headers.TryAddWithoutValidation("Authorization", authorization);
    }

    internal static string BuildCanonicalUri(string absolutePath)
    {
        if (string.IsNullOrEmpty(absolutePath) || absolutePath == "/")
        {
            return "/";
        }

        // For non-S3 AWS services (including bedrock), unescape first then double-encode every segment
        // so both pre-encoded ('%3A') and raw (':') paths consistently normalize to '%253A' in the Canonical URI.
        var segments = absolutePath.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i].Length > 0)
            {
                segments[i] = AwsUriEncode(AwsUriEncode(Uri.UnescapeDataString(segments[i])));
            }
        }

        return string.Join('/', segments);
    }

    private static string BuildCanonicalQueryString(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return string.Empty;
        }

        var raw = query.StartsWith('?') ? query[1..] : query;
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        return string.Join('&',
            raw.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(pair =>
                {
                    var eq = pair.IndexOf('=');
                    var key = eq >= 0 ? pair[..eq] : pair;
                    var val = eq >= 0 ? pair[(eq + 1)..] : string.Empty;
                    return (Key: AwsUriEncode(Uri.UnescapeDataString(key)), Val: AwsUriEncode(Uri.UnescapeDataString(val)));
                })
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .ThenBy(p => p.Val, StringComparer.Ordinal)
                .Select(p => $"{p.Key}={p.Val}"));
    }

    private static string AwsUriEncode(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            if ((b >= 'A' && b <= 'Z') ||
                (b >= 'a' && b <= 'z') ||
                (b >= '0' && b <= '9') ||
                b is (byte)'-' or (byte)'_' or (byte)'.' or (byte)'~')
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2"));
            }
        }

        return sb.ToString();
    }

    private static byte[] DeriveSigningKey(string secretAccessKey, string dateStamp, string region, string service)
    {
        var kSecret = Encoding.UTF8.GetBytes($"AWS4{secretAccessKey.Trim()}");
        var kDate = HmacSha256(kSecret, dateStamp);
        var kRegion = HmacSha256(kDate, region);
        var kService = HmacSha256(kRegion, service);
        return HmacSha256(kService, "aws4_request");
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Sha256Hex(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
