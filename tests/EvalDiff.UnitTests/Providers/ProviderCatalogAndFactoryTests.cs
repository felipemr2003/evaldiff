using System.Net;
using System.Text.Json;
using EvalDiff.Application.Providers;
using EvalDiff.Infrastructure.Providers;
using EvalDiff.Infrastructure.Providers.Bedrock;
using EvalDiff.Infrastructure.Providers.Gemini;
using EvalDiff.Infrastructure.Providers.OpenAI;
using Microsoft.Extensions.Options;

namespace EvalDiff.UnitTests.Providers;

public sealed class ProviderCatalogAndFactoryTests
{
    [Fact]
    public void Resolve_ReturnsValidationFailure_WhenProviderMatchesButIsNotConfigured()
    {
        var unconfiguredOpenAi = new OpenAiLlmClient(
            new EmptyHttpClientFactory(),
            Options.Create(new OpenAiOptions { ApiKey = "" }));
        var unconfiguredBedrock = new BedrockLlmClient(
            new EmptyHttpClientFactory(),
            Options.Create(new BedrockOptions { Region = "us-east-1" }));

        var factory = new LlmClientFactory([new FakeLlmClient(), unconfiguredOpenAi, unconfiguredBedrock]);

        var openAiResult = factory.Resolve("gpt-4o-mini");
        var bedrockResult = factory.Resolve("amazon.nova-lite-v1:0");

        Assert.True(openAiResult.IsFailure);
        Assert.Equal("LlmClient.ProviderNotConfigured", openAiResult.Error.Code);

        Assert.True(bedrockResult.IsFailure);
        Assert.Equal("LlmClient.ProviderNotConfigured", bedrockResult.Error.Code);
    }

    [Fact]
    public void ListProviders_ReturnsAllFourProviders_AndNeverExposesSecrets()
    {
        const string geminiSecret = "GEMINI_SUPER_SECRET_999";
        const string openAiSecret = "sk-proj-OPENAI_SUPER_SECRET_888";
        const string bedrockBearer = "BEDROCK_BEARER_SECRET_777";
        const string bedrockKey = "AKIA_SECRET_KEY_666";

        var httpFactory = new EmptyHttpClientFactory();
        var factory = new LlmClientFactory(
        [
            new FakeLlmClient(),
            new GeminiLlmClient(httpFactory, Options.Create(new GeminiOptions { ApiKey = geminiSecret })),
            new OpenAiLlmClient(httpFactory, Options.Create(new OpenAiOptions { ApiKey = openAiSecret })),
            new BedrockLlmClient(httpFactory, Options.Create(new BedrockOptions
            {
                Region = "us-east-1",
                BearerToken = bedrockBearer,
                AccessKeyId = bedrockKey,
                SecretAccessKey = "AWS_SECRET_555"
            }))
        ]);

        var providers = factory.ListProviders();
        Assert.Equal(4, providers.Count);
        Assert.Equal(["fake", "gemini", "openai", "bedrock"], providers.Select(p => p.Id));
        Assert.All(providers, p =>
        {
            Assert.True(p.IsConfigured);
            Assert.NotEmpty(p.Models);
        });

        var serialized = JsonSerializer.Serialize(new ProviderCatalogDto(providers));
        Assert.DoesNotContain(geminiSecret, serialized);
        Assert.DoesNotContain(openAiSecret, serialized);
        Assert.DoesNotContain(bedrockBearer, serialized);
        Assert.DoesNotContain(bedrockKey, serialized);
        Assert.DoesNotContain("AWS_SECRET_555", serialized);
    }

    [Fact]
    public void ModelPricingCatalog_UsesLongestPrefixMatchAndStripsBedrockRegionPrefix()
    {
        var fallback = new ModelPricing(9.99m, 19.99m);

        // Must match gpt-4o-mini ($0.15/$0.60), NOT gpt-4o ($2.50/$10.00)
        var datedMini = ModelPricingCatalog.Resolve("gpt-4o-mini-2024-07-18", fallback);
        Assert.Equal(0.15m, datedMini.InputPricePerMillionUsd);
        Assert.Equal(0.60m, datedMini.OutputPricePerMillionUsd);

        // Must strip regional "eu." prefix and match anthropic.claude-3-5-haiku ($0.80/$4.00)
        var regionalClaude = ModelPricingCatalog.Resolve("eu.anthropic.claude-3-5-haiku-20241022-v1:0", fallback);
        Assert.Equal(0.80m, regionalClaude.InputPricePerMillionUsd);
        Assert.Equal(4.00m, regionalClaude.OutputPricePerMillionUsd);

        // Must match gpt-4.1-nano ($0.10/$0.40), NOT gpt-4.1 ($2.00/$8.00)
        var nano = ModelPricingCatalog.Resolve("gpt-4.1-nano-2025-04-14", fallback);
        Assert.Equal(0.10m, nano.InputPricePerMillionUsd);
        Assert.Equal(0.40m, nano.OutputPricePerMillionUsd);

        // Must match o1 ($15/$60) and strip Bedrock "apac." prefix
        var o1 = ModelPricingCatalog.Resolve("o1", fallback);
        Assert.Equal(15.00m, o1.InputPricePerMillionUsd);
        Assert.Equal(60.00m, o1.OutputPricePerMillionUsd);

        var apacSonnet = ModelPricingCatalog.Resolve("apac.anthropic.claude-3-5-sonnet-20241022-v2:0", fallback);
        Assert.Equal(3.00m, apacSonnet.InputPricePerMillionUsd);
        Assert.Equal(15.00m, apacSonnet.OutputPricePerMillionUsd);

        // Unknown model falls back safely
        var unknown = ModelPricingCatalog.Resolve("custom-model-v9", fallback);
        Assert.Equal(fallback, unknown);
    }

    private sealed class EmptyHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler());
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
