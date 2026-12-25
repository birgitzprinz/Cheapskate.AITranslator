using System.Net.Http.Headers;
using System.Net;
using System.Text;
using System.Text.Json;
using Cheapskate.AITranslator.Models;
using Microsoft.Extensions.Logging;

namespace Cheapskate.AITranslator.Services;

public abstract class ChatCompletionTranslationProviderClient<TSettings> :
    AiTranslationProviderBase<TSettings>,
    IChatCompletionAiProvider
    where TSettings : ChatCompletionProviderSettings
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;

    protected ChatCompletionTranslationProviderClient(IHttpClientFactory httpClientFactory, ILogger logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string> GenerateAsync(
        string systemPrompt,
        string sourceText,
        ChatCompletionProviderSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (settings is not TSettings typedSettings)
            throw new InvalidOperationException($"Provider '{Id}' received incompatible chat-completion settings.");

        using var request = new HttpRequestMessage(HttpMethod.Post, typedSettings.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", typedSettings.ApiKey);
        var requestPayload = new Dictionary<string, object?>
        {
            ["model"] = typedSettings.Model,
            ["messages"] = new[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = sourceText }
            },
            ["temperature"] = 0.3,
            ["max_tokens"] = typedSettings.MaxOutputTokens
        };
        if (UsesGroqGptOssReasoningControls(typedSettings.Model))
        {
            requestPayload["reasoning_effort"] = "low";
            requestPayload["include_reasoning"] = false;
        }
        else if (UsesGeminiThinkingControls(typedSettings.Model))
        {
            requestPayload["reasoning_effort"] = "minimal";
        }

        request.Content = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");
        using var response = await _httpClientFactory.CreateClient().SendAsync(request, cancellationToken);
        var responseContent = await AiTranslationHttpResponse.ReadAndValidateAsync(
            response,
            Id,
            typedSettings.Endpoint,
            _logger,
            cancellationToken,
            logResponseContent: false);
        using var document = JsonDocument.Parse(responseContent);
        if (!document.RootElement.TryGetProperty("choices", out var choices)
            || choices.ValueKind != JsonValueKind.Array
            || choices.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"AI assistant provider '{Id}' returned no completion choices.");
        }

        var message = choices[0].TryGetProperty("message", out var messageElement)
            ? messageElement
            : default;
        if (message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var contentElement)
            || contentElement.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException($"AI assistant provider '{Id}' returned an invalid completion.");
        }

        var content = contentElement.GetString();
        if (string.IsNullOrWhiteSpace(content))
            throw new InvalidOperationException($"AI assistant provider '{Id}' returned an empty result.");

        return content.Trim();
    }

    public override async Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        TSettings settings,
        CancellationToken cancellationToken = default)
    {
        var entries = batch.Select(item => new { id = item.PropertyName + "|" + item.ContentLink, text = item.SourceText }).ToArray();
        var prompt = TranslationPrompts.BuildChatCompletionPrompt(batch[0].Language, batch[0].Tone, JsonSerializer.Serialize(entries));
        var predictedOutputTokens = settings.MaxOutputTokens;
        _logger.LogInformation(
            "AI translation request: provider {Provider}, model {Model}, batch size {BatchSize}, configured MaxOutputTokens {ConfiguredMaxOutputTokens}, computed max_tokens {ComputedMaxTokens}",
            Id,
            settings.Model,
            batch.Count,
            settings.MaxOutputTokens,
            predictedOutputTokens);
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.Endpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        var requestPayload = new Dictionary<string, object?>
        {
            ["model"] = settings.Model,
            ["messages"] = new[] { new { role = "user", content = prompt } },
            ["temperature"] = 0.1,
            ["max_tokens"] = predictedOutputTokens
        };
        if (UsesGroqGptOssReasoningControls(settings.Model))
        {
            requestPayload["reasoning_effort"] = "low";
            requestPayload["include_reasoning"] = false;
        }
        else if (UsesGeminiThinkingControls(settings.Model))
        {
            requestPayload["reasoning_effort"] = "minimal";
        }

        request.Content = new StringContent(JsonSerializer.Serialize(requestPayload), Encoding.UTF8, "application/json");

        using var response = await _httpClientFactory.CreateClient().SendAsync(request, cancellationToken);
        var responseContent = await AiTranslationHttpResponse.ReadAndValidateAsync(response, Id, settings.Endpoint, _logger, cancellationToken);
        using var document = JsonDocument.Parse(responseContent);
        var choice = document.RootElement.GetProperty("choices")[0];
        var finishReason = choice.TryGetProperty("finish_reason", out var finishReasonElement)
            ? finishReasonElement.GetString()
            : null;
        var content = choice.GetProperty("message").GetProperty("content").GetString() ?? string.Empty;
        content = content.Trim().Trim('`');
        if (content.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            content = content[4..].Trim();

        if (string.IsNullOrWhiteSpace(content))
        {
            _logger.LogError(
                "AI translation provider {Provider} returned empty message content. Finish reason: {FinishReason}",
                Id,
                finishReason);
            throw new InvalidOperationException($"AI translation provider '{Id}' returned empty message content.");
        }

        if (string.Equals(finishReason, "length", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning(
                "AI translation provider {Provider} truncated its JSON response at the output token limit. Attempting to recover complete translation objects from the partial response.",
                Id);
        }

        var parsedTranslations = new List<(string Id, string Text)>();
        foreach (var entry in ParseTranslationEntries(content))
        {
            if (!entry.TryGetProperty("id", out var id))
                continue;

            var translationProperty = entry.TryGetProperty("translated", out var translated)
                ? translated
                : entry.TryGetProperty("text", out var text) ? text : default;
            if (translationProperty.ValueKind == JsonValueKind.String)
            {
                parsedTranslations.Add((id.GetString() ?? string.Empty, translationProperty.GetString() ?? string.Empty));
            }
        }

        var expectedOrder = batch
            .Select(item => item.PropertyName + "|" + item.ContentLink)
            .ToList();
        var expectedIds = expectedOrder.ToHashSet(StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var unmatchedTranslations = new Queue<(string Id, string Text)>(parsedTranslations);
        foreach (var translation in parsedTranslations)
        {
            if (expectedIds.Contains(translation.Id))
            {
                result[translation.Id] = translation.Text;
                unmatchedTranslations = new Queue<(string Id, string Text)>(
                    unmatchedTranslations.Where(item => !string.Equals(item.Id, translation.Id, StringComparison.Ordinal)));
            }
        }

        // Some compatible endpoints rewrite or omit the ids despite the prompt.
        // Preserve batch order as a fallback so those responses can still be applied safely.
        foreach (var expectedId in expectedOrder.Where(id => !result.ContainsKey(id)))
        {
            while (unmatchedTranslations.Count > 0 && expectedIds.Contains(unmatchedTranslations.Peek().Id))
                unmatchedTranslations.Dequeue();

            if (unmatchedTranslations.Count == 0)
                break;

            var fallback = unmatchedTranslations.Dequeue();
            result[expectedId] = fallback.Text;
            _logger.LogWarning(
                "AI translation provider {Provider} returned unexpected translation id {ReturnedId}; mapped it by batch order to {ExpectedId}.",
                Id,
                fallback.Id,
                expectedId);
        }

        _logger.LogInformation(
            "AI translation provider {Provider} returned {ReturnedCount} translation entries; matched {MatchedCount} of {ExpectedCount} requested entries. Returned ids: {ReturnedIds}",
            Id,
            parsedTranslations.Count,
            result.Count,
            expectedIds.Count,
            string.Join(", ", parsedTranslations.Select(item => item.Id)));
        return result;
    }

    private bool UsesGroqGptOssReasoningControls(string model) =>
        Id == AiTranslationProviderIds.GroqCloud
        && (string.Equals(model, "openai/gpt-oss-20b", StringComparison.OrdinalIgnoreCase)
            || string.Equals(model, "openai/gpt-oss-120b", StringComparison.OrdinalIgnoreCase));

    private bool UsesGeminiThinkingControls(string model) =>
        Id == AiTranslationProviderIds.GeminiFlashLite
        && model.StartsWith("gemini-3.", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<JsonElement> ParseTranslationEntries(string content)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement[]>(content) ?? [];
        }
        catch (JsonException)
        {
            var entries = new List<JsonElement>();
            var objectStart = -1;
            var depth = 0;
            var inString = false;
            var escaped = false;

            for (var index = 0; index < content.Length; index++)
            {
                var character = content[index];
                if (inString)
                {
                    if (escaped)
                        escaped = false;
                    else if (character == '\\')
                        escaped = true;
                    else if (character == '"')
                        inString = false;
                    continue;
                }

                if (character == '"')
                {
                    inString = true;
                    continue;
                }

                if (character == '{')
                {
                    if (depth == 0)
                        objectStart = index;
                    depth++;
                }
                else if (character == '}' && depth > 0)
                {
                    depth--;
                    if (depth == 0 && objectStart >= 0)
                    {
                        try
                        {
                            using var objectDocument = JsonDocument.Parse(content[objectStart..(index + 1)]);
                            entries.Add(objectDocument.RootElement.Clone());
                        }
                        catch (JsonException)
                        {
                            // Ignore an incomplete or malformed object and keep any earlier results.
                        }

                        objectStart = -1;
                    }
                }
            }

            return entries;
        }
    }
}

public sealed class GeminiTranslationProviderClient(
    IHttpClientFactory httpClientFactory,
    ILogger<GeminiTranslationProviderClient> logger)
    : ChatCompletionTranslationProviderClient<GeminiProviderSettings>(httpClientFactory, logger)
{
    public override string Id => AiTranslationProviderIds.GeminiFlashLite;
    public override string LocalizationKey => "gemini";
    public override GeminiProviderSettings CreateDefaultSettings() => new()
    {
        Endpoint = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
        Model = "gemini-3.5-flash-lite"
    };
}

public sealed class GroqTranslationProviderClient(
    IHttpClientFactory httpClientFactory,
    ILogger<GroqTranslationProviderClient> logger)
    : ChatCompletionTranslationProviderClient<GroqCloudProviderSettings>(httpClientFactory, logger)
{
    public override string Id => AiTranslationProviderIds.GroqCloud;
    public override string LocalizationKey => "groq";
    public override GroqCloudProviderSettings CreateDefaultSettings() => new()
    {
        Endpoint = "https://api.groq.com/openai/v1/chat/completions",
        Model = AiTranslationSettings.GroqDefaultModel
    };
}

public sealed class OtherTranslationProviderClient(
    IHttpClientFactory httpClientFactory,
    ILogger<OtherTranslationProviderClient> logger)
    : ChatCompletionTranslationProviderClient<OpenAiCompatibleProviderSettings>(httpClientFactory, logger)
{
    public override string Id => AiTranslationProviderIds.Other;
    public override string LocalizationKey => "other";
    public override OpenAiCompatibleProviderSettings CreateDefaultSettings() => new();
}

public sealed class AzureTranslationProviderClient : AiTranslationProviderBase<AzureTranslatorProviderSettings>
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AzureTranslationProviderClient> _logger;

    public AzureTranslationProviderClient(
        IHttpClientFactory httpClientFactory,
        ILogger<AzureTranslationProviderClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public override string Id => AiTranslationProviderIds.AzureTranslator;
    public override string LocalizationKey => "azure";
    public override AzureTranslatorProviderSettings CreateDefaultSettings() => new()
    {
        Endpoint = "https://api.cognitive.microsofttranslator.com/translate?api-version=3.0"
    };

    public override async Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        AzureTranslatorProviderSettings settings,
        CancellationToken cancellationToken = default)
    {
        var endpoint = settings.Endpoint + (settings.Endpoint.Contains('?') ? "&" : "?") + "to=" + Uri.EscapeDataString(batch[0].Language);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        var apiKey = settings.ApiKey?.Trim();
        if (!string.IsNullOrWhiteSpace(apiKey))
            request.Headers.Add("Ocp-Apim-Subscription-Key", apiKey);
        if (!string.IsNullOrWhiteSpace(settings.AzureRegion))
            request.Headers.Add("Ocp-Apim-Subscription-Region", settings.AzureRegion.Trim());
        else
            _logger.LogWarning("Azure Translator region is not configured. Regional or multi-service Translator resources may reject this request.");
        _logger.LogInformation(
            "Azure Translator request: target language {Language}, API key configured {ApiKeyConfigured}, region configured {RegionConfigured}",
            batch[0].Language,
            !string.IsNullOrWhiteSpace(apiKey),
            !string.IsNullOrWhiteSpace(settings.AzureRegion));
        request.Content = new StringContent(JsonSerializer.Serialize(batch.Select(item => new { Text = item.SourceText })), Encoding.UTF8, "application/json");
        using var response = await _httpClientFactory.CreateClient().SendAsync(request, cancellationToken);
        var responseContent = await AiTranslationHttpResponse.ReadAndValidateAsync(response, Id, endpoint, _logger, cancellationToken);
        using var document = JsonDocument.Parse(responseContent);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < batch.Count && index < document.RootElement.GetArrayLength(); index++)
        {
            var translated = document.RootElement[index].GetProperty("translations")[0].GetProperty("text").GetString();
            result[batch[index].PropertyName + "|" + batch[index].ContentLink] = translated ?? string.Empty;
        }
        return result;
    }
}

public sealed class DeepLTranslationProviderClient : AiTranslationProviderBase<DeepLProviderSettings>
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<DeepLTranslationProviderClient> _logger;

    public DeepLTranslationProviderClient(
        IHttpClientFactory httpClientFactory,
        ILogger<DeepLTranslationProviderClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public override string Id => AiTranslationProviderIds.DeepLFree;
    public override string LocalizationKey => "deepl";
    public override DeepLProviderSettings CreateDefaultSettings() => new()
    {
        Endpoint = "https://api-free.deepl.com/v2/translate"
    };

    public override async Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        DeepLProviderSettings settings,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var batches = await DeepLRequestBatcher.BuildBatchesAsync(batch, cancellationToken);
        foreach (var requestBatch in batches)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.Endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", settings.ApiKey);
            request.Content = DeepLRequestBatcher.CreateContent(requestBatch);
            var requestBody = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            if (requestBody.Length > DeepLRequestBatcher.MaximumRequestBodyBytes)
                throw new InvalidOperationException("The generated DeepL request exceeds its 128 KiB request body limit.");

            using var response = await _httpClientFactory.CreateClient().SendAsync(request, cancellationToken);
            var responseContent = await AiTranslationHttpResponse.ReadAndValidateAsync(response, Id, settings.Endpoint, _logger, cancellationToken);
            using var document = JsonDocument.Parse(responseContent);
            var translations = document.RootElement.GetProperty("translations");
            for (var index = 0; index < requestBatch.Count && index < translations.GetArrayLength(); index++)
                result[requestBatch[index].PropertyName + "|" + requestBatch[index].ContentLink] = translations[index].GetProperty("text").GetString() ?? string.Empty;
        }

        return result;
    }
}

internal static class DeepLRequestBatcher
{
    public const int MaximumRequestBodyBytes = 128 * 1024;

    public static async Task<IReadOnlyList<IReadOnlyList<TranslationWorkItem>>> BuildBatchesAsync(
        IReadOnlyCollection<TranslationWorkItem> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
            return [];

        var batches = new List<IReadOnlyList<TranslationWorkItem>>();
        var current = new List<TranslationWorkItem>();
        foreach (var item in items)
        {
            current.Add(item);
            if (await GetRequestBodyLengthAsync(current, cancellationToken) <= MaximumRequestBodyBytes)
                continue;

            current.RemoveAt(current.Count - 1);
            if (current.Count > 0)
                batches.Add(current.ToArray());

            current = [item];
            if (await GetRequestBodyLengthAsync(current, cancellationToken) > MaximumRequestBodyBytes)
            {
                throw new InvalidOperationException(
                    $"DeepL cannot translate property '{item.PropertyName}' because its encoded request body exceeds the 128 KiB limit.");
            }
        }

        if (current.Count > 0)
            batches.Add(current);
        return batches;
    }

    public static FormUrlEncodedContent CreateContent(IReadOnlyCollection<TranslationWorkItem> items)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("target_lang", items.First().Language.Split('-')[0].ToUpperInvariant())
        };
        form.AddRange(items.Select(item => new KeyValuePair<string, string>("text", item.SourceText)));
        return new FormUrlEncodedContent(form);
    }

    private static async Task<int> GetRequestBodyLengthAsync(
        IReadOnlyCollection<TranslationWorkItem> items,
        CancellationToken cancellationToken)
    {
        using var content = CreateContent(items);
        var bytes = await content.ReadAsByteArrayAsync(cancellationToken);
        return bytes.Length;
    }
}

internal static class AiTranslationHttpResponse
{
    private static readonly string[] QuotaErrorMarkers =
    [
        "quota",
        "resource_exhausted",
        "insufficient_quota",
        "billing_hard_limit",
        "billing_limit",
        "credits exhausted",
        "credit balance",
        "credit limit",
        "out of credits",
        "usage limit exceeded"
    ];

    public static async Task<string> ReadAndValidateAsync(
        HttpResponseMessage response,
        string providerId,
        string endpoint,
        ILogger logger,
        CancellationToken cancellationToken,
        bool logResponseContent = true)
    {
        var content = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            if (logResponseContent)
            {
                logger.LogError(
                    "AI translation request failed. Provider: {Provider}; StatusCode: {StatusCode}; Reason: {ReasonPhrase}; Endpoint: {Endpoint}; Response: {ResponseContent}",
                    providerId,
                    (int)response.StatusCode,
                    response.ReasonPhrase,
                    endpoint,
                    content);
            }
            else
            {
                logger.LogError(
                    "AI assistant provider request failed. Provider: {Provider}; StatusCode: {StatusCode}",
                    providerId,
                    (int)response.StatusCode);
            }

            if (IsQuotaExceeded(response.StatusCode, content))
                throw new AiTranslationQuotaExceededException(providerId, response.StatusCode, content);
        }

        response.EnsureSuccessStatusCode();
        return content;
    }

    private static bool IsQuotaExceeded(HttpStatusCode statusCode, string content)
    {
        if (statusCode is HttpStatusCode.TooManyRequests || (int)statusCode == 456)
            return true;

        return QuotaErrorMarkers.Any(marker => content.Contains(marker, StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class AiTranslationQuotaExceededException : HttpRequestException
{
    public AiTranslationQuotaExceededException(
        string providerId,
        HttpStatusCode statusCode,
        string responseContent)
        : base(
            $"AI translation provider '{providerId}' reported quota exhaustion or rate limiting (HTTP {(int)statusCode}): {responseContent}",
            null,
            statusCode)
    {
        ProviderId = providerId;
    }

    public string ProviderId { get; }
}
