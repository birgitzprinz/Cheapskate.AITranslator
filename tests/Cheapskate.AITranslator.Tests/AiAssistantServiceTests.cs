using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiAssistantServiceTests
{
    [Fact]
    public async Task Translate_UsesCurrentLanguageInServerOwnedSystemPromptWithoutRequiringBackgroundJobs()
    {
        var runtime = new AiTranslationRuntimeSettings
        {
            Enabled = false,
            EnableAiAssistant = true,
            IsConfigured = true,
            ProviderId = AiTranslationProviderIds.GeminiFlashLite,
            ProviderSettings = new GeminiProviderSettings()
        };
        var client = new RecordingTranslationClient();
        var service = new AiAssistantService(new StubSettingsService(runtime), client);

        var result = await service.GenerateAsync(new AiAssistantRequest
        {
            Action = AiAssistantAction.Translate,
            SourceText = "Hello",
            Format = AiAssistantFieldFormat.PlainText
        }, "sv-SE", CancellationToken.None);

        Assert.True(service.IsAvailable);
        Assert.Equal("generated", result);
        Assert.Contains("Translate the field content into sv-SE", client.SystemPrompt);
        Assert.Contains("Do not include reasoning", client.SystemPrompt);
        Assert.Equal("Hello", client.SourceText);
    }

    [Fact]
    public async Task Ask_UsesEditorPromptOnlyForAskAndRetainsRichTextFormatInstruction()
    {
        var runtime = new AiTranslationRuntimeSettings
        {
            EnableAiAssistant = true,
            IsConfigured = true,
            ProviderSettings = new GeminiProviderSettings()
        };
        var client = new RecordingTranslationClient();
        var service = new AiAssistantService(new StubSettingsService(runtime), client);

        await service.GenerateAsync(new AiAssistantRequest
        {
            Action = AiAssistantAction.Ask,
            Prompt = "Make this more concise.",
            SourceText = "<p>A long sentence.</p>",
            Format = AiAssistantFieldFormat.RichText
        }, "en", CancellationToken.None);

        Assert.Contains("Make this more concise.", client.SystemPrompt);
        Assert.Contains("Preserve every element and its order", client.SystemPrompt);
        Assert.Contains("only existing user-facing text attributes", client.SystemPrompt);
        Assert.Contains("Preserve every other attribute exactly", client.SystemPrompt);
        Assert.Contains("do not add, remove, or change dimensions", client.SystemPrompt);
        Assert.Contains("data-* attributes", client.SystemPrompt);
        Assert.Contains("link href values", client.SystemPrompt);
        Assert.Contains("__CHEAPSKATE_AI_", client.SystemPrompt);
        Assert.Equal("<p>A long sentence.</p>", client.SourceText);
    }

    [Fact]
    public async Task DisabledOrNonChatProvider_IsRejectedBeforeGeneration()
    {
        var runtime = new AiTranslationRuntimeSettings
        {
            EnableAiAssistant = true,
            IsConfigured = true,
            ProviderSettings = new AzureTranslatorProviderSettings()
        };
        var client = new RecordingTranslationClient();
        var service = new AiAssistantService(new StubSettingsService(runtime), client);

        Assert.False(service.IsAvailable);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GenerateAsync(new AiAssistantRequest
            {
                Action = AiAssistantAction.Summarize,
                SourceText = "Hello"
            }, "en", CancellationToken.None));
        Assert.Null(client.SystemPrompt);
    }

    [Fact]
    public async Task AskWithoutPrompt_IsRejectedBeforeGeneration()
    {
        var runtime = new AiTranslationRuntimeSettings
        {
            EnableAiAssistant = true,
            IsConfigured = true,
            ProviderSettings = new GeminiProviderSettings()
        };
        var client = new RecordingTranslationClient();
        var service = new AiAssistantService(new StubSettingsService(runtime), client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GenerateAsync(new AiAssistantRequest
            {
                Action = AiAssistantAction.Ask,
                SourceText = "Hello"
            }, "en", CancellationToken.None));
        Assert.Null(client.SystemPrompt);
    }

    [Fact]
    public async Task RequestExceedingConfiguredInputTokenBudget_IsRejectedBeforeGeneration()
    {
        var runtime = new AiTranslationRuntimeSettings
        {
            EnableAiAssistant = true,
            IsConfigured = true,
            ProviderSettings = new GeminiProviderSettings
            {
                MaxInputTokens = 256,
                MaxOutputTokens = 64
            }
        };
        var client = new RecordingTranslationClient();
        var service = new AiAssistantService(new StubSettingsService(runtime), client);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GenerateAsync(new AiAssistantRequest
            {
                Action = AiAssistantAction.Summarize,
                SourceText = new string('a', 2000)
            }, "en", CancellationToken.None));

        Assert.Null(client.SystemPrompt);
    }

    private sealed class RecordingTranslationClient : IAiTranslationClient
    {
        public string? SystemPrompt { get; private set; }
        public string? SourceText { get; private set; }

        public Task<IReadOnlyDictionary<string, string>> TranslateAsync(
            IReadOnlyList<TranslationWorkItem> batch,
            AiTranslationRuntimeSettings settings,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<string> GenerateAsync(
            string systemPrompt,
            string sourceText,
            AiTranslationRuntimeSettings settings,
            CancellationToken cancellationToken = default)
        {
            SystemPrompt = systemPrompt;
            SourceText = sourceText;
            return Task.FromResult("generated");
        }
    }

    private sealed class StubSettingsService(AiTranslationRuntimeSettings settings) : IAiTranslationSettingsService
    {
        public AiTranslationRuntimeSettings Get() => settings;
        public AiTranslationSettingsPageModel GetSettingsPage() => new();
        public void Save(AiTranslationSettingsPageModel value) => throw new NotSupportedException();
        public void SaveProviderConfiguration(AiTranslationProviderConfigurationModel configuration) => throw new NotSupportedException();
        public void DeleteProviderConfiguration(string providerId) => throw new NotSupportedException();
    }
}
