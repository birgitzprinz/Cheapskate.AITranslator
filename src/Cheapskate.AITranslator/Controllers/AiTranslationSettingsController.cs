using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;

namespace Cheapskate.AITranslator.Controllers;

[Authorize(Roles = "CmsAdmins,Administrators")]
[Route("cheapskate/ai-translator/settings")]
public sealed class AiTranslationSettingsController : Controller
{
    private readonly IAiTranslationSettingsService _settings;
    private readonly ILogger<AiTranslationSettingsController> _logger;

    public AiTranslationSettingsController(
        IAiTranslationSettingsService settings,
        ILogger<AiTranslationSettingsController> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    [HttpGet]
    public IActionResult Index()
    {
        var settings = _settings.GetSettingsPage();
        MaskApiKeys(settings);

        return View(settings);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Save(AiTranslationSettingsPageModel settings)
    {
        var existingSettings = _settings.GetSettingsPage();
        var selectedProviderIsConfigured = existingSettings.ProviderConfigurations
            .Any(configuration => configuration.ProviderId == settings.ProviderId);

        if (!string.IsNullOrEmpty(settings.ProviderId) && !selectedProviderIsConfigured)
            ModelState.AddModelError(nameof(settings.ProviderId), "Add a configuration for the selected provider.");
        if (settings.Enabled && string.IsNullOrEmpty(settings.ProviderId))
            ModelState.AddModelError(nameof(settings.ProviderId), "Add a configuration for the selected provider before enabling AI translation.");

        if (!ModelState.IsValid)
        {
            settings.ProviderConfigurations = existingSettings.ProviderConfigurations;
            settings.AvailableProviders = existingSettings.AvailableProviders;
            MaskApiKeys(settings);
            return View("Index", settings);
        }

        _logger.LogInformation(
            "Saving AI translation settings: provider {Provider}, API key configured {ApiKeyConfigured}, Azure region configured {RegionConfigured}",
            settings.ProviderId,
            existingSettings.ProviderConfigurations.Any(configuration => configuration.ProviderId == settings.ProviderId
                && !string.IsNullOrWhiteSpace(configuration.ApiKey)),
            existingSettings.ProviderConfigurations.Any(configuration => configuration.ProviderId == settings.ProviderId
                && !string.IsNullOrWhiteSpace(configuration.AzureRegion)));
        settings.ProviderConfigurations = existingSettings.ProviderConfigurations;
        _settings.Save(settings);
        var savedSettings = _settings.Get();
        _logger.LogInformation(
            "AI translation settings saved: provider {Provider}, provider configuration valid {ProviderConfigured}",
            savedSettings.ProviderId,
            savedSettings.IsConfigured);
        return RedirectToAction(nameof(Index));
    }

    [HttpPost("providers")]
    [ValidateAntiForgeryToken]
    public IActionResult SaveProvider([FromForm] AiTranslationProviderConfigurationModel? configuration)
    {
        if (configuration == null)
            return BadRequest(new { message = "Select a valid AI translation provider." });

        if (!ModelState.IsValid)
        {
            _logger.LogWarning(
                "Provider configuration form validation failed for {ProviderId}: {ValidationErrors}",
                configuration.ProviderId,
                string.Join("; ", ModelState.Values
                    .SelectMany(value => value.Errors)
                    .Select(error => error.ErrorMessage)));
            return BadRequest(new { message = "The provider configuration contains invalid values." });
        }

        var existingSettings = _settings.GetSettingsPage();
        if (!existingSettings.AvailableProviders.Any(provider => provider.Id == configuration.ProviderId))
        {
            _logger.LogWarning(
                "Provider configuration request referenced an unavailable provider ID: {ProviderId}",
                configuration.ProviderId);
            return BadRequest(new { message = "Select a valid AI translation provider." });
        }

        var existingConfiguration = existingSettings.ProviderConfigurations
            .FirstOrDefault(item => item.ProviderId == configuration.ProviderId);
        if (existingConfiguration?.ApiKeyRequiresReplacement == true
            && (string.IsNullOrWhiteSpace(configuration.ApiKey)
                || configuration.ApiKey == AiTranslationSettings.MaskedApiKey))
        {
            return BadRequest(new
            {
                message = "The saved API key cannot be decrypted. Enter a replacement API key before saving this provider."
            });
        }

        if (configuration.ApiKey == AiTranslationSettings.MaskedApiKey)
            configuration.ApiKey = existingConfiguration?.ApiKey ?? string.Empty;

        configuration.ApiKey = configuration.ApiKey?.Trim() ?? string.Empty;
        configuration.AzureRegion = configuration.AzureRegion?.Trim() ?? string.Empty;
        configuration.Endpoint = configuration.Endpoint?.Trim() ?? string.Empty;
        configuration.Model = configuration.Model?.Trim() ?? string.Empty;
        _settings.SaveProviderConfiguration(configuration);
        var savedConfiguration = _settings.GetSettingsPage().ProviderConfigurations
            .First(item => item.ProviderId == configuration.ProviderId);
        _logger.LogInformation(
            "Saved AI translation provider configuration for {Provider}; API key configured {ApiKeyConfigured}, Azure region configured {RegionConfigured}",
            savedConfiguration.ProviderId,
            !string.IsNullOrWhiteSpace(savedConfiguration.ApiKey),
            !string.IsNullOrWhiteSpace(savedConfiguration.AzureRegion));

        return Ok(new
        {
            providerId = savedConfiguration.ProviderId,
            apiKey = string.IsNullOrWhiteSpace(savedConfiguration.ApiKey)
                ? string.Empty
                : AiTranslationSettings.MaskedApiKey,
            apiKeyRequiresReplacement = savedConfiguration.ApiKeyRequiresReplacement,
            endpoint = savedConfiguration.Endpoint,
            azureRegion = savedConfiguration.AzureRegion,
            model = savedConfiguration.Model,
            maxInputTokens = savedConfiguration.MaxInputTokens,
            maxOutputTokens = savedConfiguration.MaxOutputTokens
        });
    }

    [HttpDelete("providers/{providerId}")]
    [ValidateAntiForgeryToken]
    public IActionResult DeleteProvider(string providerId)
    {
        if (!_settings.GetSettingsPage().AvailableProviders.Any(provider => provider.Id == providerId))
        {
            return BadRequest(new { message = "Select a valid AI translation provider." });
        }

        _settings.DeleteProviderConfiguration(providerId);
        _logger.LogInformation("Deleted AI translation provider configuration for {ProviderId}", providerId);
        return NoContent();
    }

    private static void MaskApiKeys(AiTranslationSettingsPageModel settings)
    {
        foreach (var configuration in settings.ProviderConfigurations)
        {
            if (!string.IsNullOrWhiteSpace(configuration.ApiKey))
                configuration.ApiKey = AiTranslationSettings.MaskedApiKey;
        }
    }
}
