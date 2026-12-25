using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public interface IAiTranslationClient
{
    Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken = default);

    Task<string> GenerateAsync(
        string systemPrompt,
        string sourceText,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken = default);
}

public sealed class AiTranslationClient : IAiTranslationClient
{
    private readonly IReadOnlyDictionary<string, IAiTranslationProvider> _providers;

    public AiTranslationClient(IEnumerable<IAiTranslationProvider> providers)
    {
        _providers = providers.ToDictionary(provider => provider.Id, StringComparer.Ordinal);
    }

    public Task<IReadOnlyDictionary<string, string>> TranslateAsync(
        IReadOnlyList<TranslationWorkItem> batch,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (batch.Count == 0)
            return Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        if (!_providers.TryGetValue(settings.ProviderId, out var provider))
            throw new InvalidOperationException($"No translation provider is registered for '{settings.ProviderId}'.");

        if (settings.ProviderSettings == null)
            throw new InvalidOperationException($"Provider settings for '{settings.ProviderId}' are missing.");

        return provider.TranslateAsync(batch, settings.ProviderSettings, cancellationToken);
    }

    public Task<string> GenerateAsync(
        string systemPrompt,
        string sourceText,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!_providers.TryGetValue(settings.ProviderId, out var provider))
            throw new InvalidOperationException($"No translation provider is registered for '{settings.ProviderId}'.");

        if (provider is not IChatCompletionAiProvider chatProvider
            || settings.ProviderSettings is not ChatCompletionProviderSettings chatSettings)
        {
            throw new InvalidOperationException($"Provider '{settings.ProviderId}' does not support chat completion.");
        }

        return chatProvider.GenerateAsync(systemPrompt, sourceText, chatSettings, cancellationToken);
    }

}
