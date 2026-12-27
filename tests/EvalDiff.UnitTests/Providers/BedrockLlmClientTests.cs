using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Providers.Bedrock;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Providers;

public sealed class BedrockLlmClientTests
{
    [Theory]
    [InlineData("amazon.nova-micro-v1:0", true)]
    [InlineData("amazon.nova-lite-v1:0", true)]
    [InlineData("amazon.nova-pro-v1:0", true)]
    [InlineData("us.anthropic.claude-3-5-sonnet-20241022-v2:0", true)]
    [InlineData("eu.anthropic.claude-3-5-haiku-20241022-v1:0", true)]
    [InlineData("apac.anthropic.claude-3-5-sonnet-20241022-v2:0", true)]
    [InlineData("meta.llama3-3-70b-instruct-v1:0", true)]
    [InlineData("mistral.mistral-large-2407-v1:0", true)]
    [InlineData("us.anthropic.claude..evil", false)]
    [InlineData("amazon.nova/../../secrets", false)]
    [InlineData("gpt-4o-mini", false)]
    [InlineData("gemini-3.5-flash-lite", false)]
    [InlineData("fake-v1", false)]
    public void SupportsModel_ValidatesBedrockModelIdsAndRejectsTraversal(string modelName, bool expected)
    {
        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        Assert.Equal(expected, client.SupportsModel(modelName));
    }

    [Theory]
    [InlineData("us-east-1", true)]
    [InlineData("sa-east-1", true)]
    [InlineData("eu-central-1", true)]
    [InlineData("us-gov-west-1", true)]
    [InlineData("us-east-1.attacker.com#", false)]
    [InlineData("invalid", false)]
    [InlineData("US-EAST-1", false)]
    public void BedrockOptions_ValidatesAwsRegionAgainstSsrf(string region, bool expectedValid)
    {
        var opts = new BedrockOptions { Region = region };
        var errors = opts.Validate(new ValidationContext(opts)).ToList();
        Assert.Equal(expectedValid, errors.Count == 0);
    }

    [Fact]
    public void BedrockOptions_RejectsNonHttpsEndpointOverride()
    {
        var opts = new BedrockOptions
        {
            Region = "us-east-1",
            EndpointOverride = "http://169.254.169.254/latest/meta-data"
        };
        var errors = opts.Validate(new ValidationContext(opts)).ToList();
        Assert.Single(errors);
        Assert.Contains("https://", errors[0].ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BedrockOptions_FailsClosedOnPartialGuardrailsOrPartialIamCredentials()
    {
        var partialGuardrail = new BedrockOptions { Region = "us-east-1", GuardrailId = "gr-123" };
        Assert.Single(partialGuardrail.Validate(new ValidationContext(partialGuardrail)));

        var partialIam = new BedrockOptions { Region = "us-east-1", AccessKeyId = "AKIA_ONLY" };
        Assert.Single(partialIam.Validate(new ValidationContext(partialIam)));

        var urlWithQuery = new BedrockOptions { Region = "us-east-1", EndpointOverride = "https://bedrock.local?x=1" };
        Assert.Single(urlWithQuery.Validate(new ValidationContext(urlWithQuery)));
    }

    [Fact]
    public async Task CompleteAsync_SanitizesAwsArnErrorBody_UsingAmznErrorTypeHeader()
    {
        const string sensitiveArn = "arn:aws:iam::123456789012:role/prod-evaldiff";
        var client = CreateClient(new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(
                    $"{{\"message\":\"User: {sensitiveArn} is not authorized to perform bedrock:InvokeModel\"}}",
                    Encoding.UTF8,
                    "application/json")
            };
            resp.Headers.TryAddWithoutValidation("x-amzn-errortype", "AccessDeniedException:http://internal.amazon.com");
            return resp;
        }));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.CompleteAsync(new LlmRequest("amazon.nova-lite-v1:0", "sys", "hi")));

        Assert.Contains("AccessDeniedException", ex.Message);
        Assert.DoesNotContain(sensitiveArn, ex.Message);
    }

    [Fact]
    public void AwsSigV4Signer_DoubleEncodesColonInCanonicalUri_AndProducesDeterministicSignature()
    {
        // Bedrock model IDs contain ':' which becomes '%3A' in HTTP path and MUST become '%253A' in SigV4 Canonical URI.
        var uri = new Uri("https://bedrock-runtime.us-east-1.amazonaws.com/model/amazon.nova-lite-v1%3A0/converse");
        var canonicalUri = AwsSigV4Signer.BuildCanonicalUri(uri.AbsolutePath);

        Assert.Equal("/model/amazon.nova-lite-v1%253A0/converse", canonicalUri);
    }

    [Fact]
    public async Task AwsSigV4Signer_SignsRequestWithSessionToken_AndIsDeterministicForFixedTimestamp()
    {
        var timestamp = new DateTimeOffset(2026, 6, 15, 12, 30, 0, TimeSpan.Zero);

        using var req1 = new HttpRequestMessage(
            HttpMethod.Post,
            "https://bedrock-runtime.us-east-1.amazonaws.com/model/us.anthropic.claude-3-5-sonnet-20241022-v2%3A0/converse")
        {
            Content = new StringContent("{\"messages\":[]}", Encoding.UTF8, "application/json")
        };
        using var req2 = new HttpRequestMessage(
            HttpMethod.Post,
            "https://bedrock-runtime.us-east-1.amazonaws.com/model/us.anthropic.claude-3-5-sonnet-20241022-v2%3A0/converse")
        {
            Content = new StringContent("{\"messages\":[]}", Encoding.UTF8, "application/json")
        };

        await AwsSigV4Signer.SignAsync(req1, "us-east-1", "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "SESSION_TOKEN_123", timestamp);
        await AwsSigV4Signer.SignAsync(req2, "us-east-1", "AKIAIOSFODNN7EXAMPLE", "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", "SESSION_TOKEN_123", timestamp);

        var auth1 = req1.Headers.GetValues("Authorization").Single();
        var auth2 = req2.Headers.GetValues("Authorization").Single();

        Assert.Equal(auth1, auth2);
        Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20260615/us-east-1/bedrock/aws4_request,", auth1);
        Assert.Contains("SignedHeaders=content-type;host;x-amz-content-sha256;x-amz-date;x-amz-security-token,", auth1);
        Assert.Equal("20260615T123000Z", req1.Headers.GetValues("X-Amz-Date").Single());
        Assert.Equal("SESSION_TOKEN_123", req1.Headers.GetValues("X-Amz-Security-Token").Single());
    }

    [Fact]
    public async Task AwsSigV4DelegatingHandler_ResignsCleanlyAcrossRetries()
    {
        var seenAuthHeaders = new List<string>();
        var innerStub = new StubHandler(req =>
        {
            seenAuthHeaders.Add(req.Headers.GetValues("Authorization").Single());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var signingHandler = new AwsSigV4DelegatingHandler(Options.Create(new BedrockOptions
        {
            Region = "sa-east-1",
            AccessKeyId = "AKIA_TEST",
            SecretAccessKey = "SECRET_TEST"
        }))
        {
            InnerHandler = innerStub
        };

        using var invoker = new HttpMessageInvoker(signingHandler);
        using var req = new HttpRequestMessage(
            HttpMethod.Post,
            "https://bedrock-runtime.sa-east-1.amazonaws.com/model/amazon.nova-micro-v1%3A0/converse")
        {
            Content = new StringContent("{\"messages\":[]}", Encoding.UTF8, "application/json")
        };

        await invoker.SendAsync(req, CancellationToken.None);
        await invoker.SendAsync(req, CancellationToken.None);

        Assert.Equal(2, seenAuthHeaders.Count);
        Assert.All(seenAuthHeaders, h => Assert.StartsWith("AWS4-HMAC-SHA256 Credential=AKIA_TEST/", h));
        Assert.Single(req.Headers.GetValues("Authorization"));
        Assert.Single(req.Headers.GetValues("X-Amz-Date"));
    }

    [Fact]
    public async Task CompleteAsync_UsesBearerAuthAndGuardrails_AndComputesRegionalPrefixPricing()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHandler(async req =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync();

            const string json = """
                {
                  "output": {
                    "message": {
                      "role": "assistant",
                      "content": [{ "text": "{\"answer\":\"Cancel up to 24h before pickup.\"}" }]
                    }
                  },
                  "stopReason": "end_turn",
                  "usage": { "inputTokens": 1000, "outputTokens": 500 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var opts = new BedrockOptions
        {
            Region = "us-east-1",
            BearerToken = "bedrock-api-token",
            GuardrailId = "gr-prod-123",
            GuardrailVersion = "2"
        };

        var client = CreateClient(handler, opts);
        var response = await client.CompleteAsync(new LlmRequest(
            Model: "us.anthropic.claude-3-5-sonnet-20241022-v2:0",
            SystemPrompt: "Be helpful.",
            UserPrompt: "How do I cancel?",
            Temperature: 0.0,
            ResponseMimeType: "application/json"));

        Assert.NotNull(capturedRequest);
        Assert.Equal(
            "https://bedrock-runtime.us-east-1.amazonaws.com/model/us.anthropic.claude-3-5-sonnet-20241022-v2%3A0/converse",
            capturedRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization?.Scheme);
        Assert.Equal("bedrock-api-token", capturedRequest.Headers.Authorization?.Parameter);

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gr-prod-123", doc.RootElement.GetProperty("guardrailConfig").GetProperty("guardrailIdentifier").GetString());
        Assert.Equal("2", doc.RootElement.GetProperty("guardrailConfig").GetProperty("guardrailVersion").GetString());

        Assert.Equal("{\"answer\":\"Cancel up to 24h before pickup.\"}", response.Text);
        Assert.False(response.BlockedBySafetyFilter);

        // Claude 3.5 Sonnet (after stripping "us." prefix): $3.00/1M in, $15.00/1M out
        // (1000/1M * 3.00) + (500/1M * 15.00) = 0.003 + 0.0075 = 0.0105
        Assert.Equal(0.0105m, response.CostUsd);
    }

    [Theory]
    [InlineData("guardrail_intervened")]
    [InlineData("content_filtered")]
    public async Task CompleteAsync_MapsGuardrailAndContentFilterStopReasons_ToBlockedBySafetyFilter(string stopReason)
    {
        var json = $$"""
            {
              "output": { "message": { "role": "assistant", "content": [{ "text": "Blocked by guardrail." }] } },
              "stopReason": "{{stopReason}}",
              "usage": { "inputTokens": 45, "outputTokens": 5 }
            }
            """;

        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

        var response = await client.CompleteAsync(new LlmRequest("amazon.nova-lite-v1:0", "sys", "attack"));

        Assert.True(response.BlockedBySafetyFilter);
        Assert.Equal(stopReason, response.BlockReason);
        Assert.Equal(string.Empty, response.Text);
    }

    private static BedrockLlmClient CreateClient(HttpMessageHandler handler, BedrockOptions? options = null)
    {
        var httpClient = new HttpClient(handler);
        return new BedrockLlmClient(
            new SingleHttpClientFactory(httpClient),
            Options.Create(options ?? new BedrockOptions { Region = "us-east-1", BearerToken = "test-token" }));
    }

    private sealed class SingleHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> sync) : this(r => Task.FromResult(sync(r))) { }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request);
    }
}
