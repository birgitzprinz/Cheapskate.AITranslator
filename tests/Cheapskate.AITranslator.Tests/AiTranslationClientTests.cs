using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using EPiServer.Core;
using Hangfire;
using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiTranslationClientTests
{
    [Fact]
    public void ProvidersExposeDistinctTypedSettingsAndStableIdentifiers()
    {
        var clientFactory = new RecordingHttpClientFactory(new RecordingHandler("{}"));
        IAiTranslationProvider[] providers =
        [
            new GeminiTranslationProviderClient(clientFactory, NullLogger<GeminiTranslationProviderClient>.Instance),
            new AzureTranslationProviderClient(clientFactory, NullLogger<AzureTranslationProviderClient>.Instance),
            new DeepLTranslationProviderClient(clientFactory, NullLogger<DeepLTranslationProviderClient>.Instance),
            new GroqTranslationProviderClient(clientFactory, NullLogger<GroqTranslationProviderClient>.Instance),
            new OtherTranslationProviderClient(clientFactory, NullLogger<OtherTranslationProviderClient>.Instance)
        ];

        Assert.Equal(5, providers.Select(provider => provider.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.IsType<GeminiProviderSettings>(
            providers.Single(provider => provider.Id == AiTranslationProviderIds.GeminiFlashLite).CreateDefaultSettings());
        Assert.IsType<AzureTranslatorProviderSettings>(
            providers.Single(provider => provider.Id == AiTranslationProviderIds.AzureTranslator).CreateDefaultSettings());
        Assert.IsType<DeepLProviderSettings>(
            providers.Single(provider => provider.Id == AiTranslationProviderIds.DeepLFree).CreateDefaultSettings());
        Assert.False(providers.Single(provider => provider.Id == AiTranslationProviderIds.AzureTranslator).UsesChatCompletionApi);
        Assert.True(providers.Single(provider => provider.Id == AiTranslationProviderIds.GroqCloud).UsesChatCompletionApi);
    }

    [Theory]
    [InlineData(AiTranslationProvider.GeminiFlashLite, AiTranslationProviderIds.GeminiFlashLite)]
    [InlineData(AiTranslationProvider.AzureTranslator, AiTranslationProviderIds.AzureTranslator)]
    [InlineData(AiTranslationProvider.DeepLFree, AiTranslationProviderIds.DeepLFree)]
    [InlineData(AiTranslationProvider.GroqCloud, AiTranslationProviderIds.GroqCloud)]
    [InlineData(AiTranslationProvider.Other, AiTranslationProviderIds.Other)]
    public void LegacyProviderIdsMapToStableIdentifiers(AiTranslationProvider legacyProvider, string providerId)
    {
        Assert.Equal(providerId, AiTranslationProviderIds.FromLegacy(legacyProvider));
    }

    [Fact]
    public void ProviderSettings_AreMappedAndSerializedUsingTheirConcreteType()
    {
        var clientFactory = new RecordingHttpClientFactory(new RecordingHandler("{}"));
        var provider = new GeminiTranslationProviderClient(
            clientFactory,
            NullLogger<GeminiTranslationProviderClient>.Instance);
        var configuration = new AiTranslationProviderConfigurationModel
        {
            ProviderId = provider.Id,
            ApiKey = "test-key",
            Model = "gemini-test",
            MaxInputTokens = 4096,
            MaxOutputTokens = 1024
        };

        var settings = Assert.IsType<GeminiProviderSettings>(provider.CreateSettings(configuration));
        var roundTrip = Assert.IsType<GeminiProviderSettings>(
            provider.DeserializeSettings(provider.SerializeSettings(settings)));

        Assert.Equal("test-key", roundTrip.ApiKey);
        Assert.Equal("gemini-test", roundTrip.Model);
        Assert.Equal(4096, roundTrip.MaxInputTokens);
        Assert.Equal(1024, roundTrip.MaxOutputTokens);
    }

    [Fact]
    public async Task Gemini_UsesBearerKeyAndExtractsJsonTranslations()
    {
        var handler = new RecordingHandler("{\"choices\":[{\"message\":{\"content\":\"[{\\\"id\\\":\\\"Title|42\\\",\\\"translated\\\":\\\"Hallo\\\"}]\"}}]}");
        var client = CreateClient(handler);
        var providerSettings = new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-3.5-flash-lite"
        };
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, providerSettings);

        var result = await client.TranslateAsync([WorkItem()], settings);

        Assert.Equal("Hallo", result["Title|42"]);
        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        Assert.Equal(providerSettings.ApiKey, handler.Request.Headers.Authorization.Parameter);
        Assert.Contains("Return no Markdown, analysis, reasoning, explanation", handler.RequestBody);
        Assert.Contains("programming syntax and identifiers", handler.RequestBody);
        Assert.Contains("legal citations", handler.RequestBody);
        Assert.Contains("cryptographic values, and hashes", handler.RequestBody);
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("minimal", requestBody.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.False(requestBody.RootElement.TryGetProperty("include_reasoning", out _));
    }

    [Fact]
    public async Task Gemini_RecoversCompleteEntriesFromTruncatedJsonResponse()
    {
        var handler = new RecordingHandler("{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"[{\\\"id\\\":\\\"Title|42\\\",\\\"translated\\\":\\\"Hallo\\\"}, {\\\"id\\\":\\\"Body|42\\\",\\\"translated\\\":\\\"Unvollstaendig\"}}]}");
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });

        var result = await client.TranslateAsync([WorkItem()], settings);

        Assert.Equal("Hallo", result["Title|42"]);
    }

    [Fact]
    public async Task AzureTranslator_SendsSubscriptionKeyAndMapsBatchResponse()
    {
        var handler = new RecordingHandler("[{\"translations\":[{\"text\":\"Bonjour\"}]}]");
        var client = CreateClient(handler);
        var providerSettings = new AzureTranslatorProviderSettings
        {
            Endpoint = "https://example.test/translate?api-version=3.0",
            ApiKey = GetSecret("CHEAPSKATE_AZURE_TRANSLATOR_API_KEY")
        };
        var settings = RuntimeSettings(AiTranslationProviderIds.AzureTranslator, providerSettings);

        var result = await client.TranslateAsync([WorkItem()], settings);

        Assert.Equal("Bonjour", result["Title|42"]);
        Assert.Equal(providerSettings.ApiKey, handler.Request!.Headers.GetValues("Ocp-Apim-Subscription-Key").Single());
        Assert.Contains("to=fr", handler.Request.RequestUri!.Query);
    }

    [Fact]
    public async Task AzureTranslator_429WithoutQuotaMarker_IsTypedForHangfireRetryExclusion()
    {
        var client = CreateClient(new RecordingHandler("Too many requests", HttpStatusCode.TooManyRequests));
        var settings = RuntimeSettings(AiTranslationProviderIds.AzureTranslator, new AzureTranslatorProviderSettings
        {
            Endpoint = "https://example.test/translate?api-version=3.0",
            ApiKey = GetSecret("CHEAPSKATE_AZURE_TRANSLATOR_API_KEY")
        });

        var exception = await Assert.ThrowsAsync<AiTranslationQuotaExceededException>(
            () => client.TranslateAsync([WorkItem()], settings));

        Assert.Equal(AiTranslationProviderIds.AzureTranslator, exception.ProviderId);
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
    }

    [Fact]
    public async Task ChatCompletionProvider429WithoutQuotaMarker_IsTypedForHangfireRetryExclusion()
    {
        var client = CreateClient(new RecordingHandler("Too many requests", HttpStatusCode.TooManyRequests));
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });

        var exception = await Assert.ThrowsAsync<AiTranslationQuotaExceededException>(
            () => client.TranslateAsync([WorkItem()], settings));

        Assert.Equal(AiTranslationProviderIds.GeminiFlashLite, exception.ProviderId);
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
    }

    [Fact]
    public async Task ChatCompletionProvider_GeneratesOneResponseUsingSeparateSystemAndContentMessages()
    {
        var handler = new RecordingHandler("{\"choices\":[{\"message\":{\"content\":\"A reviewed result\"}}]}");
        var client = CreateClient(handler);
        var providerSettings = new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-3.5-flash-lite"
        };
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, providerSettings);

        var result = await client.GenerateAsync("Return only the answer.", "Source content", settings);

        Assert.Equal("A reviewed result", result);
        Assert.Equal(providerSettings.ApiKey, handler.Request!.Headers.Authorization!.Parameter);
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        var messages = requestBody.RootElement.GetProperty("messages");
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal("Return only the answer.", messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("Source content", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task GenerateAsync_RejectsPureTranslationProvider()
    {
        var client = CreateClient(new RecordingHandler("{}"));
        var settings = RuntimeSettings(AiTranslationProviderIds.AzureTranslator, new AzureTranslatorProviderSettings
        {
            Endpoint = "https://example.test/translate",
            ApiKey = GetSecret("CHEAPSKATE_AZURE_TRANSLATOR_API_KEY")
        });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GenerateAsync("system", "source", settings));
    }

    [Fact]
    public async Task GenerateAsync_PropagatesCancellation()
    {
        var client = CreateClient(new RecordingHandler("{\"choices\":[{\"message\":{\"content\":\"result\"}}]}"));
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GenerateAsync("system", "source", settings, cancellation.Token));
    }

    [Fact]
    public async Task GenerateAsync_RejectsMalformedProviderResponse()
    {
        var client = CreateClient(new RecordingHandler("{\"choices\":[]}"));
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.GenerateAsync("system", "source", settings));
    }

    [Fact]
    public async Task DeepL_SplitsBatchesToKeepEncodedRequestBodiesWithin128KiB()
    {
        var handler = new RecordingDeepLHandler();
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.DeepLFree, new DeepLProviderSettings
        {
            Endpoint = "https://example.test/deepl",
            ApiKey = GetSecret("CHEAPSKATE_DEEPL_API_KEY")
        });
        var batch = new[]
        {
            WorkItem() with { SourceText = new string('a', 48 * 1024) },
            WorkItem() with { PropertyName = "Body", SourceText = new string('b', 48 * 1024) },
            WorkItem() with { PropertyName = "Summary", SourceText = new string('c', 48 * 1024) }
        };

        var result = await client.TranslateAsync(batch, settings);

        Assert.Equal(2, handler.RequestBodies.Count);
        Assert.All(handler.RequestBodies, body => Assert.True(body.Length <= 128 * 1024));
        Assert.Equal(3, result.Count);
        Assert.Equal("translated", result["Summary|42"]);
    }

    [Fact]
    public async Task DeepL_RejectsSingleTextWhoseEncodedRequestBodyExceeds128KiB()
    {
        var handler = new RecordingDeepLHandler();
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.DeepLFree, new DeepLProviderSettings
        {
            Endpoint = "https://example.test/deepl",
            ApiKey = GetSecret("CHEAPSKATE_DEEPL_API_KEY")
        });
        var item = WorkItem() with { SourceText = string.Concat(Enumerable.Repeat("😀", 20_000)) };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.TranslateAsync([item], settings));

        Assert.Contains("128 KiB", exception.Message);
        Assert.Empty(handler.RequestBodies);
    }

    [Fact]
    public async Task Groq_UsesOpenAiCompatibleRequestAndExtractsTranslation()
    {
        var handler = new RecordingHandler("{\"choices\":[{\"message\":{\"content\":\"```json\\n[{\\\"id\\\":\\\"Title|42\\\",\\\"translated\\\":\\\"Hola\\\"}]\\n```\"}}]}");
        var client = CreateClient(handler);
        var providerSettings = new GroqCloudProviderSettings
        {
            Endpoint = "https://example.test/groq",
            ApiKey = GetSecret("CHEAPSKATE_GROQ_API_KEY"),
            Model = "llama-3.1-8b-instant"
        };
        var settings = RuntimeSettings(AiTranslationProviderIds.GroqCloud, providerSettings);

        var result = await client.TranslateAsync([WorkItem()], settings);

        Assert.Equal("Hola", result["Title|42"]);
        Assert.Equal(providerSettings.ApiKey, handler.Request!.Headers.Authorization!.Parameter);
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal(providerSettings.Model, requestBody.RootElement.GetProperty("model").GetString());
        Assert.False(requestBody.RootElement.TryGetProperty("reasoning_effort", out _));
        Assert.False(requestBody.RootElement.TryGetProperty("include_reasoning", out _));
    }

    [Fact]
    public async Task GroqGptOss_DisablesReturnedReasoningAndUsesLowEffort()
    {
        var handler = new RecordingHandler(
            "{\"choices\":[{\"message\":{\"content\":\"[{\\\"id\\\":\\\"Title|42\\\",\\\"translated\\\":\\\"Olá\\\"}]\",\"reasoning\":\"internal reasoning\"}}]}");
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.GroqCloud, new GroqCloudProviderSettings
        {
            Endpoint = "https://example.test/groq",
            ApiKey = GetSecret("CHEAPSKATE_GROQ_API_KEY"),
            Model = "openai/gpt-oss-20b"
        });

        var result = await client.TranslateAsync([WorkItem()], settings);

        Assert.Equal("Olá", result["Title|42"]);
        using var requestBody = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("low", requestBody.RootElement.GetProperty("reasoning_effort").GetString());
        Assert.False(requestBody.RootElement.GetProperty("include_reasoning").GetBoolean());
    }

    [Fact]
    public async Task ChatCompletionProvider_EmptyContentWithReasoning_FailsExplicitly()
    {
        var handler = new RecordingHandler(
            "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"\",\"reasoning\":\"internal reasoning\"}}]}");
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.GroqCloud, new GroqCloudProviderSettings
        {
            Endpoint = "https://example.test/groq",
            ApiKey = GetSecret("CHEAPSKATE_GROQ_API_KEY"),
            Model = "openai/gpt-oss-20b"
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.TranslateAsync([WorkItem()], settings));

        Assert.Contains("empty message content", exception.Message);
    }

    [Fact]
    public async Task ProviderQuotaExceeded_IsTypedForHangfireRetryExclusion()
    {
        var handler = new RecordingHandler(
            "{\"error\":{\"code\":\"RESOURCE_EXHAUSTED\",\"message\":\"Quota exceeded\"}}",
            HttpStatusCode.TooManyRequests);
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });

        var exception = await Assert.ThrowsAsync<AiTranslationQuotaExceededException>(
            () => client.TranslateAsync([WorkItem()], settings));

        Assert.Equal(AiTranslationProviderIds.GeminiFlashLite, exception.ProviderId);
        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);

        var retry = typeof(AiTranslationJobProcessor)
            .GetMethod(nameof(AiTranslationJobProcessor.ExecuteAsync))!
            .GetCustomAttribute<AutomaticRetryAttribute>();
        Assert.NotNull(retry);
        Assert.Equal(10, retry.Attempts);
        Assert.Contains(typeof(AiTranslationQuotaExceededException), retry.ExceptOn);
    }

    [Fact]
    public async Task TransientProviderFailure_RemainsRetryableHttpRequestException()
    {
        var handler = new RecordingHandler("provider temporarily unavailable", HttpStatusCode.ServiceUnavailable);
        var client = CreateClient(handler);
        var settings = RuntimeSettings(AiTranslationProviderIds.GeminiFlashLite, new GeminiProviderSettings
        {
            Endpoint = "https://example.test/gemini",
            ApiKey = GetSecret("CHEAPSKATE_GEMINI_API_KEY"),
            Model = "gemini-2.5-flash-lite"
        });

        var exception = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.TranslateAsync([WorkItem()], settings));

        Assert.IsNotType<AiTranslationQuotaExceededException>(exception);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, exception.StatusCode);
    }

    private static AiTranslationRuntimeSettings RuntimeSettings(
        string providerId,
        AiTranslationProviderSettings settings) =>
        new()
        {
            ProviderId = providerId,
            ProviderSettings = settings,
            IsConfigured = true
        };

    private static AiTranslationClient CreateClient(HttpMessageHandler handler)
    {
        var httpClientFactory = new RecordingHttpClientFactory(handler);
        return new AiTranslationClient([
            new GeminiTranslationProviderClient(httpClientFactory, NullLogger<GeminiTranslationProviderClient>.Instance),
            new AzureTranslationProviderClient(httpClientFactory, NullLogger<AzureTranslationProviderClient>.Instance),
            new DeepLTranslationProviderClient(httpClientFactory, NullLogger<DeepLTranslationProviderClient>.Instance),
            new GroqTranslationProviderClient(httpClientFactory, NullLogger<GroqTranslationProviderClient>.Instance),
            new OtherTranslationProviderClient(httpClientFactory, NullLogger<OtherTranslationProviderClient>.Instance)
        ]);
    }

    private static TranslationWorkItem WorkItem() =>
        new("job", new ContentReference(42), "fr", "Title", "Hello");

    private static string GetSecret(string name) =>
        Environment.GetEnvironmentVariable(name) ?? "unit-test-key-not-a-secret";

    private sealed class RecordingHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public RecordingHttpClientFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private readonly string _response;
        private readonly HttpStatusCode _statusCode;

        public RecordingHandler(string response, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _response = response;
            _statusCode = statusCode;
        }

        public HttpRequestMessage? Request { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(_response, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class RecordingDeepLHandler : HttpMessageHandler
    {
        public List<byte[]> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            RequestBodies.Add(body);
            var form = Encoding.UTF8.GetString(body);
            var textCount = form.Split("&text=", StringSplitOptions.None).Length - 1
                + (form.StartsWith("text=", StringComparison.Ordinal) ? 1 : 0);
            var translations = Enumerable.Range(0, textCount)
                .Select(_ => new { text = "translated" });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { translations }), Encoding.UTF8, "application/json")
            };
        }
    }
}
