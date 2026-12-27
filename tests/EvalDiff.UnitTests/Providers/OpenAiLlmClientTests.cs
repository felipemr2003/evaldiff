using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text;
using System.Text.Json;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Providers.OpenAI;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Providers;

public sealed class OpenAiLlmClientTests
{
    [Theory]
    [InlineData("gpt-4o-mini", true)]
    [InlineData("gpt-4.1-mini", true)]
    [InlineData("gpt-4o", true)]
    [InlineData("chatgpt-4o-latest", true)]
    [InlineData("o1", true)]
    [InlineData("o3", true)]
    [InlineData("o4-mini", true)]
    [InlineData("o3-mini", true)]
    [InlineData("GPT-4O-MINI", true)]
    [InlineData("gpt-4o..evil", false)]
    [InlineData("gpt-4o/../../secret", false)]
    [InlineData("gemini-3.5-flash-lite", false)]
    [InlineData("amazon.nova-lite-v1:0", false)]
    [InlineData("fake-v1", false)]
    [InlineData("", false)]
    public void SupportsModel_ValidatesOpenAiPrefixesAndRejectsTraversal(string modelName, bool expected)
    {
        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        Assert.Equal(expected, client.SupportsModel(modelName));
    }

    [Fact]
    public async Task CompleteAsync_SendsBearerOrgProjectHeaders_AndComputesPerModelFinOpsCost()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;

        var handler = new StubHandler(async req =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync();

            const string json = """
                {
                  "choices": [
                    {
                      "message": { "role": "assistant", "content": "{\"answer\":\"Refund within 7 days.\"}" },
                      "finish_reason": "stop"
                    }
                  ],
                  "usage": { "prompt_tokens": 2000, "completion_tokens": 1000 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var options = new OpenAiOptions
        {
            ApiKey = "sk-test-secret",
            BaseUrl = "https://api.openai.com",
            OrganizationId = "org-evaldiff",
            ProjectId = "proj-qa"
        };

        var client = CreateClient(handler, options);
        var response = await client.CompleteAsync(new LlmRequest(
            Model: "gpt-4o",
            SystemPrompt: "Return valid JSON.",
            UserPrompt: "Refund policy?",
            Temperature: 0.2));

        Assert.NotNull(capturedRequest);
        Assert.Equal("https://api.openai.com/v1/chat/completions", capturedRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer", capturedRequest.Headers.Authorization?.Scheme);
        Assert.Equal("sk-test-secret", capturedRequest.Headers.Authorization?.Parameter);
        Assert.Contains("org-evaldiff", capturedRequest.Headers.GetValues("OpenAI-Organization"));
        Assert.Contains("proj-qa", capturedRequest.Headers.GetValues("OpenAI-Project"));

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("gpt-4o", doc.RootElement.GetProperty("model").GetString());
        Assert.Equal(0.2, doc.RootElement.GetProperty("temperature").GetDouble(), 4);

        Assert.Equal("{\"answer\":\"Refund within 7 days.\"}", response.Text);
        Assert.Equal(2000, response.InputTokens);
        Assert.Equal(1000, response.OutputTokens);
        Assert.False(response.BlockedBySafetyFilter);

        // gpt-4o catalog: $2.50 / 1M input, $10.00 / 1M output
        // (2000/1M * 2.50) + (1000/1M * 10.00) = 0.005 + 0.010 = 0.015
        Assert.Equal(0.015m, response.CostUsd);
    }

    [Fact]
    public async Task CompleteAsync_AppendsJsonInstruction_WhenJsonObjectRequestedWithoutJsonKeyword()
    {
        string? capturedBody = null;
        var handler = new StubHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            const string json = """
                {
                  "choices": [{ "message": { "role": "assistant", "content": "{\"verdict\":\"PASS\"}" }, "finish_reason": "stop" }],
                  "usage": { "prompt_tokens": 50, "completion_tokens": 10 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(handler);
        await client.CompleteAsync(new LlmRequest(
            Model: "gpt-4o-mini",
            SystemPrompt: "Be concise.",
            UserPrompt: "Classify sentiment.",
            ResponseMimeType: "application/json"));

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.Equal("json_object", doc.RootElement.GetProperty("response_format").GetProperty("type").GetString());
        var sysMsg = doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("JSON", sysMsg, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CompleteAsync_OmitsTemperatureAndUsesDeveloperRole_ForReasoningModels()
    {
        string? capturedBody = null;
        var handler = new StubHandler(async req =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync();
            const string json = """
                {
                  "choices": [{ "message": { "role": "assistant", "content": "ok" }, "finish_reason": "stop" }],
                  "usage": { "prompt_tokens": 100, "completion_tokens": 20 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(handler);
        await client.CompleteAsync(new LlmRequest("o3", "Think carefully.", "Solve 2+2", Temperature: 0.7));

        Assert.NotNull(capturedBody);
        using var doc = JsonDocument.Parse(capturedBody!);
        Assert.False(doc.RootElement.TryGetProperty("temperature", out _));
        Assert.Equal("developer", doc.RootElement.GetProperty("messages")[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task CompleteAsync_SanitizesUpstreamErrorBody_AndRejectsUnsupportedModelDirectly()
    {
        const string leakedSecret = "sk-proj-LEAKED_KEY_999";
        var errorPayload = $$"""
            {
              "error": {
                "message": "Incorrect API key provided: {{leakedSecret}}",
                "type": "invalid_request_error",
                "code": "invalid_api_key"
              }
            }
            """;

        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent(errorPayload, Encoding.UTF8, "application/json")
        }));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.CompleteAsync(new LlmRequest("gpt-4o-mini", "sys", "hi")));

        Assert.Contains("invalid_api_key", ex.Message);
        Assert.DoesNotContain(leakedSecret, ex.Message);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.CompleteAsync(new LlmRequest("../evil", "sys", "hi")));
    }

    [Fact]
    public async Task CompleteAsync_DoesNotDuplicateV1Path_WhenBaseUrlEndsWithV1()
    {
        Uri? capturedUri = null;
        var handler = new StubHandler(req =>
        {
            capturedUri = req.RequestUri;
            const string json = """
                {
                  "choices": [{ "message": { "role": "assistant", "content": "ok" }, "finish_reason": "stop" }],
                  "usage": { "prompt_tokens": 10, "completion_tokens": 5 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var client = CreateClient(handler, new OpenAiOptions
        {
            ApiKey = "sk-test",
            BaseUrl = "https://gateway.corp.local/v1/"
        });

        await client.CompleteAsync(new LlmRequest("gpt-4o-mini", "sys", "hi"));

        Assert.Equal("https://gateway.corp.local/v1/chat/completions", capturedUri?.ToString());
    }

    [Theory]
    [InlineData("content_filter", null, "content_filter")]
    [InlineData("stop", "I cannot assist with that request.", "refusal: I cannot assist with that request.")]
    public async Task CompleteAsync_MapsContentFilterAndRefusal_ToBlockedBySafetyFilter(
        string finishReason,
        string? refusal,
        string expectedReason)
    {
        var refusalJson = refusal is null ? "null" : $"\"{refusal}\"";
        var payload = $$"""
            {
              "choices": [
                {
                  "message": { "role": "assistant", "content": null, "refusal": {{refusalJson}} },
                  "finish_reason": "{{finishReason}}"
                }
              ],
              "usage": { "prompt_tokens": 80, "completion_tokens": 12 }
            }
            """;

        var client = CreateClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        }));

        var response = await client.CompleteAsync(new LlmRequest("gpt-4o-mini", "sys", "adversarial"));

        Assert.True(response.BlockedBySafetyFilter);
        Assert.Equal(expectedReason, response.BlockReason);
        Assert.Equal(string.Empty, response.Text);
    }

    [Fact]
    public void OpenAiOptions_RejectsNonHttpsBaseUrl()
    {
        var opts = new OpenAiOptions { BaseUrl = "http://insecure.openai.local" };
        var results = opts.Validate(new ValidationContext(opts)).ToList();
        Assert.Single(results);
        Assert.Contains("https://", results[0].ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static OpenAiLlmClient CreateClient(HttpMessageHandler handler, OpenAiOptions? options = null)
    {
        var httpClient = new HttpClient(handler);
        return new OpenAiLlmClient(
            new SingleHttpClientFactory(httpClient),
            Options.Create(options ?? new OpenAiOptions { ApiKey = "sk-test" }));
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
