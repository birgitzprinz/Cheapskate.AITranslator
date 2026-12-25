using Cheapskate.AITranslator.Controllers;
using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiTranslationSettingsControllerTests
{
    [Fact]
    public void Save_IgnoresProviderConfigurationsAndOnlySavesPageSettings()
    {
        var settingsService = new StubSettingsService();
        settingsService.ExistingSettings.ProviderConfigurations =
        [
            new AiTranslationProviderConfigurationModel { ProviderId = AiTranslationProviderIds.GeminiFlashLite }
        ];
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.Save(new AiTranslationSettingsPageModel
        {
            ProviderConfigurations =
            [
                new AiTranslationProviderConfigurationModel { ProviderId = AiTranslationProviderIds.GeminiFlashLite },
                new AiTranslationProviderConfigurationModel { ProviderId = AiTranslationProviderIds.GeminiFlashLite }
            ]
        });

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(settingsService.WasSaved);
        Assert.Single(settingsService.SavedSettings!.ProviderConfigurations);
    }

    [Fact]
    public void Save_AllowsNoSelectedProviderWhenAiTranslationIsDisabled()
    {
        var settingsService = new StubSettingsService();
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.Save(new AiTranslationSettingsPageModel
        {
            Enabled = false,
            ProviderId = string.Empty
        });

        Assert.IsType<RedirectToActionResult>(result);
        Assert.True(settingsService.WasSaved);
        Assert.False(settingsService.SavedSettings!.Enabled);
        Assert.Equal(string.Empty, settingsService.SavedSettings.ProviderId);
    }

    [Fact]
    public void SaveProvider_PreservesMaskedKeyAndPersistsConfigurationImmediately()
    {
        var settingsService = new StubSettingsService();
        settingsService.ExistingSettings.ProviderConfigurations =
        [
            new AiTranslationProviderConfigurationModel
            {
                ProviderId = AiTranslationProviderIds.GeminiFlashLite,
                ApiKey = "saved-gemini-key"
            }
        ];
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.SaveProvider(new AiTranslationProviderConfigurationModel
        {
            ProviderId = AiTranslationProviderIds.GeminiFlashLite,
            ApiKey = AiTranslationSettings.MaskedApiKey,
            Model = " gemini-3.5-flash-lite "
        });

        Assert.IsType<OkObjectResult>(result);
        Assert.False(settingsService.WasSaved);
        Assert.Equal("saved-gemini-key", settingsService.SavedProviderConfiguration!.ApiKey);
        Assert.Equal("gemini-3.5-flash-lite", settingsService.SavedProviderConfiguration.Model);
    }

    [Fact]
    public void SaveProvider_RequiresReplacementKeyWhenSavedKeyCannotBeDecrypted()
    {
        var settingsService = new StubSettingsService();
        settingsService.ExistingSettings.ProviderConfigurations =
        [
            new AiTranslationProviderConfigurationModel
            {
                ProviderId = AiTranslationProviderIds.GeminiFlashLite,
                ApiKeyRequiresReplacement = true
            }
        ];
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.SaveProvider(new AiTranslationProviderConfigurationModel
        {
            ProviderId = AiTranslationProviderIds.GeminiFlashLite,
            ApiKey = string.Empty,
            Model = "gemini-3.5-flash-lite"
        });

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Null(settingsService.SavedProviderConfiguration);
    }

    [Fact]
    public void SaveProvider_AcceptsReplacementKeyWhenSavedKeyCannotBeDecrypted()
    {
        var settingsService = new StubSettingsService();
        settingsService.ExistingSettings.ProviderConfigurations =
        [
            new AiTranslationProviderConfigurationModel
            {
                ProviderId = AiTranslationProviderIds.GeminiFlashLite,
                ApiKeyRequiresReplacement = true
            }
        ];
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.SaveProvider(new AiTranslationProviderConfigurationModel
        {
            ProviderId = AiTranslationProviderIds.GeminiFlashLite,
            ApiKey = "replacement-key",
            Model = "gemini-3.5-flash-lite"
        });

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal("replacement-key", settingsService.SavedProviderConfiguration!.ApiKey);
        Assert.False(settingsService.SavedProviderConfiguration.ApiKeyRequiresReplacement);
    }

    [Fact]
    public void DeleteProvider_DeletesImmediatelyWithoutSavingPageSettings()
    {
        var settingsService = new StubSettingsService();
        var controller = new AiTranslationSettingsController(
            settingsService,
            NullLogger<AiTranslationSettingsController>.Instance);

        var result = controller.DeleteProvider(AiTranslationProviderIds.GeminiFlashLite);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(AiTranslationProviderIds.GeminiFlashLite, settingsService.DeletedProvider);
        Assert.False(settingsService.WasSaved);
    }

    private sealed class StubSettingsService : IAiTranslationSettingsService
    {
        public AiTranslationSettingsPageModel ExistingSettings { get; } = new()
        {
            AvailableProviders =
            [
                new AiTranslationProviderOption(AiTranslationProviderIds.GeminiFlashLite, "gemini", true),
                new AiTranslationProviderOption(AiTranslationProviderIds.AzureTranslator, "azure", false),
                new AiTranslationProviderOption(AiTranslationProviderIds.DeepLFree, "deepl", false),
                new AiTranslationProviderOption(AiTranslationProviderIds.GroqCloud, "groq", true),
                new AiTranslationProviderOption(AiTranslationProviderIds.Other, "other", true)
            ]
        };
        public AiTranslationSettingsPageModel? SavedSettings { get; private set; }
        public AiTranslationProviderConfigurationModel? SavedProviderConfiguration { get; private set; }
        public string? DeletedProvider { get; private set; }
        public bool WasSaved => SavedSettings != null;

        public AiTranslationRuntimeSettings Get() => new();

        public AiTranslationSettingsPageModel GetSettingsPage() => new()
        {
            Enabled = ExistingSettings.Enabled,
            ProviderId = ExistingSettings.ProviderId,
            ConserveApiCalls = ExistingSettings.ConserveApiCalls,
            ProviderConfigurations = ExistingSettings.ProviderConfigurations.ToList(),
            AvailableProviders = ExistingSettings.AvailableProviders.ToList()
        };

        public void Save(AiTranslationSettingsPageModel settings) => SavedSettings = settings;

        public void SaveProviderConfiguration(AiTranslationProviderConfigurationModel configuration)
        {
            configuration.ApiKeyRequiresReplacement = false;
            ExistingSettings.ProviderConfigurations.RemoveAll(item => item.ProviderId == configuration.ProviderId);
            ExistingSettings.ProviderConfigurations.Add(configuration);
            SavedProviderConfiguration = configuration;
        }

        public void DeleteProviderConfiguration(string providerId)
        {
            ExistingSettings.ProviderConfigurations.RemoveAll(item => item.ProviderId == providerId);
            DeletedProvider = providerId;
        }
    }
}
