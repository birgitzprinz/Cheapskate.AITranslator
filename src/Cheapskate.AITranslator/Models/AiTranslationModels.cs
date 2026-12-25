namespace Cheapskate.AITranslator.Models;

// Retained for compatibility with previously persisted records; the encrypted-settings upgrade discards old provider keys.
public enum AiTranslationProvider
{
    GeminiFlashLite,
    AzureTranslator,
    DeepLFree,
    GroqCloud,
    Other,
    None = 5
}

public static class AiTranslationProviderIds
{
    public const string GeminiFlashLite = "gemini-flash-lite";
    public const string AzureTranslator = "azure-translator";
    public const string DeepLFree = "deepl-free";
    public const string GroqCloud = "groq-cloud";
    public const string Other = "other";

    public static string? FromLegacy(AiTranslationProvider provider) =>
        provider switch
        {
            AiTranslationProvider.GeminiFlashLite => GeminiFlashLite,
            AiTranslationProvider.AzureTranslator => AzureTranslator,
            AiTranslationProvider.DeepLFree => DeepLFree,
            AiTranslationProvider.GroqCloud => GroqCloud,
            AiTranslationProvider.Other => Other,
            _ => null
        };
}

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum TranslationTone
{
    Neutral,
    Humorous,
    Sarcastic,
    Formal,
    Academic,
    Casual,
    Business
}

// Keep this legacy Dynamic Data Store shape unchanged so the upgrade can safely remove old stores.
public sealed class AiTranslationSettings
{
    public const string MaskedApiKey = "********";
    public const string GroqDefaultModel = "openai/gpt-oss-20b";
    public const int DefaultMaxInputTokens = 8192;
    public const int DefaultMaxOutputTokens = 2048;

    public bool Enabled { get; set; }
    public AiTranslationProvider Provider { get; set; } = AiTranslationProvider.GeminiFlashLite;
    public string Endpoint { get; set; } = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
    public string ApiKey { get; set; } = string.Empty;
    public string AzureRegion { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.5-flash-lite";
    public int MaxInputTokens { get; set; } = DefaultMaxInputTokens;
    public int MaxOutputTokens { get; set; } = DefaultMaxOutputTokens;
    public bool ConserveApiCalls { get; set; } = true;
    public bool ProviderConfigurationsMigrated { get; set; }

}

// Keep this legacy Dynamic Data Store shape unchanged so the upgrade can safely remove old stores.
public sealed class AiTranslationProviderConfiguration
{
    public AiTranslationProvider Provider { get; set; }
    public string Endpoint { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string AzureRegion { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int MaxInputTokens { get; set; } = AiTranslationSettings.DefaultMaxInputTokens;
    public int MaxOutputTokens { get; set; } = AiTranslationSettings.DefaultMaxOutputTokens;

}

public abstract class AiTranslationProviderSettings
{
    public string ApiKey { get; set; } = string.Empty;
}

public abstract class ChatCompletionProviderSettings : AiTranslationProviderSettings
{
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int MaxInputTokens { get; set; } = AiTranslationSettings.DefaultMaxInputTokens;
    public int MaxOutputTokens { get; set; } = AiTranslationSettings.DefaultMaxOutputTokens;
}

public sealed class GeminiProviderSettings : ChatCompletionProviderSettings { }

public sealed class GroqCloudProviderSettings : ChatCompletionProviderSettings { }

public sealed class OpenAiCompatibleProviderSettings : ChatCompletionProviderSettings { }

public sealed class AzureTranslatorProviderSettings : AiTranslationProviderSettings
{
    public string Endpoint { get; set; } = string.Empty;
    public string AzureRegion { get; set; } = string.Empty;
}

public sealed class DeepLProviderSettings : AiTranslationProviderSettings
{
    public string Endpoint { get; set; } = string.Empty;
}

public sealed class AiTranslationProviderConfigurationModel
{
    public string? ProviderId { get; set; }
    public string? ApiKey { get; set; }
    public bool ApiKeyRequiresReplacement { get; set; }
    public string? Endpoint { get; set; }
    public string? AzureRegion { get; set; }
    public string? Model { get; set; }
    public int MaxInputTokens { get; set; } = AiTranslationSettings.DefaultMaxInputTokens;
    public int MaxOutputTokens { get; set; } = AiTranslationSettings.DefaultMaxOutputTokens;
}

public sealed record AiTranslationProviderOption(
    string Id,
    string LocalizationKey,
    bool UsesChatCompletionApi);

public sealed class AiTranslationSettingsPageModel
{
    public bool Enabled { get; set; }
    public bool EnableAiAssistant { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public bool ConserveApiCalls { get; set; } = true;
    public List<AiTranslationProviderConfigurationModel> ProviderConfigurations { get; set; } = [];
    public List<AiTranslationProviderOption> AvailableProviders { get; set; } = [];
}

public sealed class AiTranslationRuntimeSettings
{
    public bool Enabled { get; set; }
    public bool EnableAiAssistant { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public bool ConserveApiCalls { get; set; } = true;
    public bool IsConfigured { get; set; }
    public AiTranslationProviderSettings? ProviderSettings { get; set; }

    public bool UsesChatCompletionApi => ProviderSettings is ChatCompletionProviderSettings;
    public bool IsAiAssistantAvailable => EnableAiAssistant && IsConfigured && UsesChatCompletionApi;
}

public sealed class AiTranslationSettingsRecord
{
    public bool Enabled { get; set; }
    public bool EnableAiAssistant { get; set; }
    public string ProviderId { get; set; } = string.Empty;
    public bool ConserveApiCalls { get; set; } = true;
}

public sealed class AiTranslationProviderSettingsRecord
{
    public string ProviderId { get; set; } = string.Empty;
    public string SettingsJson { get; set; } = string.Empty;
}

public sealed record TranslationWorkItem(
    string JobId,
    EPiServer.Core.ContentReference ContentLink,
    string Language,
    string PropertyName,
    string SourceText,
    TranslationTone Tone = TranslationTone.Neutral,
    int? ProjectId = null);

public static class AiTranslationPropertyNames
{
    public const string ContentName = "$content-name";
}

public enum TranslationJobState
{
    Queued,
    Running,
    Completed,
    Failed
}

public sealed class TranslationJobStatus
{
    public string JobId { get; init; } = string.Empty;
    public TranslationJobState State { get; set; }
    public int Total { get; set; }
    public int Translated { get; set; }
    public int Completed { get; set; }
    public string? Error { get; set; }
}
