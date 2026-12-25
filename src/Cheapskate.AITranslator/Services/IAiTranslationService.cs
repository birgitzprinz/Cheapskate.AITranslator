using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public interface IAiTranslationSettingsService
{
    AiTranslationRuntimeSettings Get();
    AiTranslationSettingsPageModel GetSettingsPage();
    void Save(AiTranslationSettingsPageModel settings);
    void SaveProviderConfiguration(AiTranslationProviderConfigurationModel configuration);
    void DeleteProviderConfiguration(string providerId);
}

public interface IAiAssistantService
{
    bool IsAvailable { get; }

    Task<string> GenerateAsync(
        AiAssistantRequest request,
        string targetLanguage,
        CancellationToken cancellationToken);
}

public interface ITranslationJobQueue
{
    string Enqueue(
        IReadOnlyCollection<TranslationWorkItem> items,
        string pageId,
        string sourceLanguage,
        string targetLanguage);
    TranslationJobStatus? GetStatus(string jobId);
}
