using System.Text.Json;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public interface IAiTranslationProvider
{
    string Id { get; }
    string LocalizationKey { get; }
    bool UsesChatCompletionApi { get; }

    AiTranslationProviderSettings CreateDefaultSettings();
    AiTranslationProviderSettings CreateSettings(AiTranslationProviderConfigurationModel configuration);
    AiTranslationProviderConfigurationModel ToConfiguration(AiTranslationProviderSettings settings);
    AiTranslationProviderSettings DeserializeSettings(string settingsJson);
    string SerializeSettings(AiTranslationProviderSettings settings);
    bool IsConfigured(AiTranslationProviderSettings? settings);

    Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        AiTranslationProviderSettings settings,
        CancellationToken cancellationToken = default);
}

public interface IChatCompletionAiProvider : IAiTranslationProvider
{
    Task<string> GenerateAsync(
        string systemPrompt,
        string sourceText,
        ChatCompletionProviderSettings settings,
        CancellationToken cancellationToken = default);
}

public interface IAiTranslationProvider<TSettings> : IAiTranslationProvider
    where TSettings : AiTranslationProviderSettings
{
    new TSettings CreateDefaultSettings();
    TSettings DeserializeTypedSettings(string settingsJson);

    Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        TSettings settings,
        CancellationToken cancellationToken = default);
}

public abstract class AiTranslationProviderBase<TSettings> : IAiTranslationProvider<TSettings>
    where TSettings : AiTranslationProviderSettings
{
    public abstract string Id { get; }
    public abstract string LocalizationKey { get; }
    public bool UsesChatCompletionApi => typeof(ChatCompletionProviderSettings).IsAssignableFrom(typeof(TSettings));

    public abstract TSettings CreateDefaultSettings();

    AiTranslationProviderSettings IAiTranslationProvider.CreateDefaultSettings() => CreateDefaultSettings();
    AiTranslationProviderSettings IAiTranslationProvider.CreateSettings(
        AiTranslationProviderConfigurationModel configuration) => CreateSettings(configuration);

    public TSettings CreateSettings(AiTranslationProviderConfigurationModel configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!string.Equals(configuration.ProviderId, Id, StringComparison.Ordinal))
            throw new InvalidOperationException($"Provider settings for '{configuration.ProviderId}' cannot be used by '{Id}'.");

        var settings = CreateDefaultSettings();
        settings.ApiKey = configuration.ApiKey?.Trim() ?? string.Empty;
        if (settings is ChatCompletionProviderSettings chatSettings)
        {
            chatSettings.Endpoint = UseConfiguredEndpoint(chatSettings.Endpoint, configuration.Endpoint);
            chatSettings.Model = configuration.Model?.Trim() ?? chatSettings.Model;
            chatSettings.MaxInputTokens = configuration.MaxInputTokens;
            chatSettings.MaxOutputTokens = configuration.MaxOutputTokens;
        }
        else if (settings is AzureTranslatorProviderSettings azureSettings)
        {
            azureSettings.AzureRegion = configuration.AzureRegion?.Trim() ?? string.Empty;
            azureSettings.Endpoint = UseConfiguredEndpoint(azureSettings.Endpoint, configuration.Endpoint);
        }
        else if (settings is DeepLProviderSettings deepLSettings)
        {
            deepLSettings.Endpoint = UseConfiguredEndpoint(deepLSettings.Endpoint, configuration.Endpoint);
        }

        return settings;
    }

    public AiTranslationProviderConfigurationModel ToConfiguration(AiTranslationProviderSettings settings)
    {
        var typedSettings = RequireSettings(settings);
        var configuration = new AiTranslationProviderConfigurationModel
        {
            ProviderId = Id,
            ApiKey = typedSettings.ApiKey
        };
        if (typedSettings is ChatCompletionProviderSettings chatSettings)
        {
            configuration.Endpoint = chatSettings.Endpoint;
            configuration.Model = chatSettings.Model;
            configuration.MaxInputTokens = chatSettings.MaxInputTokens;
            configuration.MaxOutputTokens = chatSettings.MaxOutputTokens;
        }
        else if (typedSettings is AzureTranslatorProviderSettings azureSettings)
        {
            configuration.Endpoint = azureSettings.Endpoint;
            configuration.AzureRegion = azureSettings.AzureRegion;
        }
        else if (typedSettings is DeepLProviderSettings deepLSettings)
        {
            configuration.Endpoint = deepLSettings.Endpoint;
        }

        return configuration;
    }

    public AiTranslationProviderSettings DeserializeSettings(string settingsJson) =>
        DeserializeTypedSettings(settingsJson);

    public TSettings DeserializeTypedSettings(string settingsJson) =>
        JsonSerializer.Deserialize<TSettings>(settingsJson)
        ?? throw new InvalidOperationException($"Could not deserialize settings for provider '{Id}'.");

    public string SerializeSettings(AiTranslationProviderSettings settings) =>
        JsonSerializer.Serialize(RequireSettings(settings));

    public bool IsConfigured(AiTranslationProviderSettings? settings)
    {
        if (settings is not TSettings typedSettings || string.IsNullOrWhiteSpace(typedSettings.ApiKey))
            return false;

        return typedSettings switch
        {
            ChatCompletionProviderSettings chat => !string.IsNullOrWhiteSpace(chat.Endpoint)
                && !string.IsNullOrWhiteSpace(chat.Model),
            AzureTranslatorProviderSettings azure => !string.IsNullOrWhiteSpace(azure.Endpoint),
            DeepLProviderSettings deepL => !string.IsNullOrWhiteSpace(deepL.Endpoint),
            _ => false
        };
    }

    public Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        AiTranslationProviderSettings settings,
        CancellationToken cancellationToken = default) =>
        TranslateAsync(batch, RequireSettings(settings), cancellationToken);

    public abstract Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        TSettings settings,
        CancellationToken cancellationToken = default);

    protected TSettings RequireSettings(AiTranslationProviderSettings settings) =>
        settings as TSettings
        ?? throw new InvalidOperationException($"Provider '{Id}' received incompatible settings '{settings.GetType().Name}'.");

    private static string UseConfiguredEndpoint(string defaultEndpoint, string? configuredEndpoint) =>
        string.IsNullOrWhiteSpace(configuredEndpoint)
            ? defaultEndpoint
            : configuredEndpoint.Trim();
}
