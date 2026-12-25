using System.Net;
using System.Text;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.Gemini;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Providers;

public sealed class GeminiLlmClientTests
{
    [Theory]
    [InlineData("gemini-2.5-flash", true)]
    [InlineData("GEMINI-2.5-PRO", true)]
    [InlineData("fake-v1", false)]
    [InlineData("gpt-4o-mini", false)]
    public void SupportsModel_MatchesOnlyGeminiPrefix(string modelName, bool expected)
    {
        var client = CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        Assert.Equal(expected, client.SupportsModel(modelName));
    }

    [Fact]
    public async Task CompleteAsync_SendsKeyInHeader_ParsesResponse_AndComputesDecimalCost()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var stubHandler = new StubHttpMessageHandler(async req =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync();

            const string geminiJson = """
                {
                  "candidates": [
                    {
                      "content": {
                        "role": "model",
                        "parts": [
                          { "text": "{\"answer\":\"Cancel anytime in Settings.\"}" }
                        ]
                      }
                    }
                  ],
                  "usageMetadata": {
                    "promptTokenCount": 1000,
                    "candidatesTokenCount": 500
                  }
                }
                """;

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiJson, Encoding.UTF8, "application/json")
            };
        });

        var options = new GeminiOptions
        {
            ApiKey = "test-secret-key",
            BaseUrl = "https://generativelanguage.googleapis.com/v1beta",
            InputPricePerMillionTokensUsd = 0.15m,
            OutputPricePerMillionTokensUsd = 0.60m
        };

        var client = CreateClient(stubHandler, options);

        var response = await client.CompleteAsync(new LlmRequest(
            Model: "gemini-2.5-flash",
            SystemPrompt: "Return valid JSON.",
            UserPrompt: "How do I cancel?",
            Temperature: 0.0));

        Assert.NotNull(capturedRequest);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent",
            capturedRequest!.RequestUri!.ToString());
        Assert.DoesNotContain("test-secret-key", capturedRequest.RequestUri.ToString());
        Assert.True(capturedRequest.Headers.TryGetValues("x-goog-api-key", out var headerValues));
        Assert.Contains("test-secret-key", headerValues);
        Assert.Contains("Return valid JSON.", capturedBody);
        Assert.Contains("How do I cancel?", capturedBody);

        Assert.Equal("{\"answer\":\"Cancel anytime in Settings.\"}", response.Text);
        Assert.Equal(1000, response.InputTokens);
        Assert.Equal(500, response.OutputTokens);
        // (1000 / 1_000_000 * 0.15) + (500 / 1_000_000 * 0.60) = 0.00015 + 0.00030 = 0.00045
        Assert.Equal(0.00045m, response.CostUsd);
    }

    [Fact]
    public async Task CompleteAsync_ThrowsClearError_WhenApiKeyIsMissing()
    {
        var client = CreateClient(
            new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)),
            new GeminiOptions { ApiKey = "" });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.CompleteAsync(new LlmRequest("gemini-2.5-flash", "sys", "hi")));

        Assert.Contains("user-secrets", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LlmClientFactory_ResolvesGeminiAndFakeProviders()
    {
        var geminiClient = CreateClient(new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        var factory = new LlmClientFactory([new FakeLlmClient(), geminiClient]);

        var resolvedGemini = factory.Resolve("gemini-2.5-flash");
        var resolvedFake = factory.Resolve("fake-v1");

        Assert.True(resolvedGemini.IsSuccess);
        Assert.Equal("Gemini", resolvedGemini.Value.ProviderName);
        Assert.True(resolvedFake.IsSuccess);
        Assert.Equal("Fake", resolvedFake.Value.ProviderName);
    }

    [Fact]
    public async Task CompleteAsync_IncludesResponseMimeType_OnlyWhenRequested()
    {
        var capturedBodies = new List<string>();
        var stubHandler = new StubHttpMessageHandler(async req =>
        {
            capturedBodies.Add(await req.Content!.ReadAsStringAsync());
            const string geminiJson = """
                {
                  "candidates": [
                    { "content": { "role": "model", "parts": [{ "text": "{\"verdict\":\"PASS\",\"reason\":\"ok\"}" }] } }
                  ],
                  "usageMetadata": { "promptTokenCount": 10, "candidatesTokenCount": 5 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(geminiJson, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(stubHandler);

        await client.CompleteAsync(new LlmRequest("gemini-2.5-flash", "sys", "hi"));
        await client.CompleteAsync(new LlmRequest("gemini-2.5-flash", "sys", "hi", ResponseMimeType: "application/json"));

        Assert.DoesNotContain("responseMimeType", capturedBodies[0]);
        Assert.Contains("\"responseMimeType\":\"application/json\"", capturedBodies[1]);
    }

    [Fact]
    public async Task CompleteAsync_ReturnsBlockedLlmResponse_WhenSafetyFilterTriggers()
    {
        var stubHandler = new StubHttpMessageHandler(_ =>
        {
            const string blockedJson = """
                {
                  "promptFeedback": { "blockReason": "SAFETY" },
                  "usageMetadata": { "promptTokenCount": 42, "candidatesTokenCount": 0 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(blockedJson, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(stubHandler);
        var response = await client.CompleteAsync(new LlmRequest("gemini-3.5-flash-lite", "sys", "adversarial"));

        Assert.True(response.BlockedBySafetyFilter);
        Assert.Equal("SAFETY", response.BlockReason);
        Assert.Equal(string.Empty, response.Text);
        Assert.Equal(42, response.InputTokens);
    }

    private static GeminiLlmClient CreateClient(HttpMessageHandler handler, GeminiOptions? options = null)
    {
        var httpClient = new HttpClient(handler);
        var factory = new SingleClientHttpClientFactory(httpClient);
        return new GeminiLlmClient(factory, Options.Create(options ?? new GeminiOptions { ApiKey = "test-key" }));
    }

    private sealed class SingleClientHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncHandler)
            : this(req => Task.FromResult(syncHandler(req)))
        {
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            handler(request);
    }
}
