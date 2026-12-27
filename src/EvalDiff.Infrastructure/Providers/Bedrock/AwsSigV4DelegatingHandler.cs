using Microsoft.Extensions.Options;

namespace EvalDiff.Infrastructure.Providers.Bedrock;

/// <summary>
/// Inner DelegatingHandler chained AFTER Polly resilience so every retry attempt receives a fresh
/// X-Amz-Date timestamp and valid AWS SigV4 Authorization header when IAM credentials are configured.
/// </summary>
public sealed class AwsSigV4DelegatingHandler(IOptions<BedrockOptions> options) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var cfg = options.Value;
        if (cfg.UseSigV4Auth)
        {
            await AwsSigV4Signer.SignAsync(
                request,
                cfg.Region.Trim(),
                cfg.AccessKeyId,
                cfg.SecretAccessKey,
                cfg.SessionToken,
                timestampOverride: null,
                cancellationToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
