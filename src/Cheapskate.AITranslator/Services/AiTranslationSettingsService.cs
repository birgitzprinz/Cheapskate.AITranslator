using EPiServer.Data.Dynamic;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationSettingsService : IAiTranslationSettingsService
{
    private const string LegacySettingsStoreName = "Cheapskate.AITranslator.Settings";
    private const string LegacyProviderConfigurationsStoreName = "Cheapskate.AITranslator.ProviderConfigurations";
    private const string SettingsStoreName = "Cheapskate.AITranslator.Settings.v2";
    private const string PreviousProviderSettingsStoreName = "Cheapskate.AITranslator.ProviderSettings.v2";
    private const string ProviderSettingsStoreName = "Cheapskate.AITranslator.ProviderSettings.v3";
    private readonly object _sync = new();
    private readonly IReadOnlyDictionary<string, IAiTranslationProvider> _providers;
    private readonly AiTranslationApiKeyProtector _apiKeyProtector;

    public AiTranslationSettingsService(
        IEnumerable<IAiTranslationProvider> providers,
        AiTranslationApiKeyProtector apiKeyProtector)
    {
        _providers = providers.ToDictionary(provider => provider.Id, StringComparer.Ordinal);
        _apiKeyProtector = apiKeyProtector;
    }

    public AiTranslationRuntimeSettings Get()
    {
        lock (_sync)
        {
            return GetCore();
        }
    }

    public AiTranslationSettingsPageModel GetSettingsPage()
    {
        lock (_sync)
        {
            var settings = GetCore();
            var configurations = GetProviderConfigurations();
            var hasActiveConfiguration = configurations.Any(configuration => configuration.ProviderId == settings.ProviderId);
            return new AiTranslationSettingsPageModel
            {
                Enabled = settings.Enabled && hasActiveConfiguration,
                ProviderId = hasActiveConfiguration ? settings.ProviderId : string.Empty,
                ConserveApiCalls = settings.ConserveApiCalls,
                ProviderConfigurations = configurations,
                AvailableProviders = _providers.Values
                    .Select(provider => new AiTranslationProviderOption(provider.Id, provider.LocalizationKey))
                    .ToList()
            };
        }
    }

    public void Save(AiTranslationSettingsPageModel settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_sync)
        {
            if (!string.IsNullOrEmpty(settings.ProviderId))
            {
                if (!_providers.ContainsKey(settings.ProviderId))
                    throw new InvalidOperationException($"Unknown AI translation provider '{settings.ProviderId}'.");
                if (!LoadProviderSettings().Any(configuration => configuration.ProviderId == settings.ProviderId))
                    throw new InvalidOperationException($"AI translation provider '{settings.ProviderId}' has no saved configuration.");
            }
            else if (settings.Enabled)
            {
                throw new InvalidOperationException("AI translation cannot be enabled without a selected provider.");
            }

            SaveSettings(new AiTranslationSettingsRecord
            {
                Enabled = settings.Enabled,
                ProviderId = settings.ProviderId,
                ConserveApiCalls = settings.ConserveApiCalls
            });
        }
    }

    public void SaveProviderConfiguration(AiTranslationProviderConfigurationModel configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.ProviderId)
            || !_providers.TryGetValue(configuration.ProviderId, out var provider))
            throw new InvalidOperationException($"Unknown AI translation provider '{configuration.ProviderId}'.");

        var typedSettings = provider.CreateSettings(configuration);
        typedSettings.ApiKey = _apiKeyProtector.Encrypt(typedSettings.ApiKey);
        var record = new AiTranslationProviderSettingsRecord
        {
            ProviderId = provider.Id,
            SettingsJson = provider.SerializeSettings(typedSettings)
        };

        lock (_sync)
        {
            var configurations = LoadProviderSettings();
            var existingIndex = configurations.FindIndex(item => item.ProviderId == provider.Id);
            if (existingIndex < 0)
                configurations.Add(record);
            else
                configurations[existingIndex] = record;
            SaveProviderSettings(configurations);
        }
    }

    public void DeleteProviderConfiguration(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
            throw new InvalidOperationException("A provider ID is required.");

        lock (_sync)
        {
            var configurations = LoadProviderSettings();
            if (configurations.RemoveAll(configuration => configuration.ProviderId == providerId) == 0)
                return;

            SaveProviderSettings(configurations);
            var settings = LoadSettings();
            if (settings?.ProviderId == providerId)
            {
                SaveSettings(new AiTranslationSettingsRecord
                {
                    Enabled = false,
                    ProviderId = string.Empty,
                    ConserveApiCalls = settings.ConserveApiCalls
                });
            }
        }
    }

    private AiTranslationRuntimeSettings GetCore()
    {
        var providerSettings = LoadProviderSettings();
        var settings = LoadSettings() ?? new AiTranslationSettingsRecord();

        var activeConfiguration = providerSettings.FirstOrDefault(configuration => configuration.ProviderId == settings.ProviderId);
        AiTranslationProviderSettings? typedSettings = null;
        var isConfigured = false;
        if (activeConfiguration != null && _providers.TryGetValue(settings.ProviderId, out var provider))
        {
            typedSettings = DeserializeDecryptedSettings(provider, activeConfiguration);
            isConfigured = provider.IsConfigured(typedSettings);
        }

        return new AiTranslationRuntimeSettings
        {
            Enabled = settings.Enabled,
            ProviderId = settings.ProviderId,
            ConserveApiCalls = settings.ConserveApiCalls,
            IsConfigured = isConfigured,
            ProviderSettings = typedSettings
        };
    }

    private List<AiTranslationProviderConfigurationModel> GetProviderConfigurations()
    {
        var configurations = new List<AiTranslationProviderConfigurationModel>();
        foreach (var record in LoadProviderSettings())
        {
            if (!_providers.TryGetValue(record.ProviderId, out var provider))
                continue;

            var typedSettings = DeserializeDecryptedSettings(provider, record);
            configurations.Add(provider.ToConfiguration(typedSettings));
        }

        return configurations;
    }

    private AiTranslationProviderSettings DeserializeDecryptedSettings(
        IAiTranslationProvider provider,
        AiTranslationProviderSettingsRecord record)
    {
        var settings = provider.DeserializeSettings(record.SettingsJson);
        settings.ApiKey = _apiKeyProtector.Decrypt(settings.ApiKey);
        return settings;
    }

    private static AiTranslationSettingsRecord? LoadSettings() =>
        DynamicDataStoreFactory.Instance.GetStore(SettingsStoreName)?
            .LoadAll<AiTranslationSettingsRecord>()
            .FirstOrDefault();

    private List<AiTranslationProviderSettingsRecord> LoadProviderSettings()
    {
        var factory = DynamicDataStoreFactory.Instance;
        var store = factory.GetStore(ProviderSettingsStoreName);
        if (store == null)
        {
            RetireUnencryptedProviderSettings(factory);
            store = factory.CreateStore(ProviderSettingsStoreName, typeof(AiTranslationProviderSettingsRecord));
        }

        return store.LoadAll<AiTranslationProviderSettingsRecord>().ToList();
    }

    private static void RetireUnencryptedProviderSettings(DynamicDataStoreFactory factory)
    {
        var previousSettings = LoadSettings();

        factory.DeleteStore(PreviousProviderSettingsStoreName, deleteObjects: true);
        factory.DeleteStore(LegacyProviderConfigurationsStoreName, deleteObjects: true);
        factory.DeleteStore(LegacySettingsStoreName, deleteObjects: true);

        SaveSettings(new AiTranslationSettingsRecord
        {
            Enabled = false,
            ProviderId = string.Empty,
            ConserveApiCalls = previousSettings?.ConserveApiCalls ?? true
        });
    }

    private static void SaveSettings(AiTranslationSettingsRecord settings)
    {
        var factory = DynamicDataStoreFactory.Instance;
        factory.DeleteStore(SettingsStoreName, deleteObjects: true);
        factory.CreateStore(SettingsStoreName, typeof(AiTranslationSettingsRecord)).Save(settings);
    }

    private static void SaveProviderSettings(IEnumerable<AiTranslationProviderSettingsRecord> configurations)
    {
        var factory = DynamicDataStoreFactory.Instance;
        factory.DeleteStore(ProviderSettingsStoreName, deleteObjects: true);
        var store = factory.CreateStore(ProviderSettingsStoreName, typeof(AiTranslationProviderSettingsRecord));
        foreach (var configuration in configurations)
            store.Save(configuration);
    }
}
