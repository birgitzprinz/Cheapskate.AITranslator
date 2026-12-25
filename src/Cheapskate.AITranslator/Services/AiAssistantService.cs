using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public sealed class AiAssistantService(
    IAiTranslationSettingsService settingsService,
    IAiTranslationClient translationClient) : IAiAssistantService
{
    public bool IsAvailable => settingsService.Get().IsAiAssistantAvailable;

    public async Task<string> GenerateAsync(
        AiAssistantRequest request,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);

        var settings = settingsService.Get();
        if (!settings.IsAiAssistantAvailable)
            throw new InvalidOperationException("The AI assistant is not enabled for the active provider.");
        if (!Enum.IsDefined(request.Action) || !Enum.IsDefined(request.Format) || !Enum.IsDefined(request.Tone))
            throw new ArgumentException("The AI assistant request contains an unsupported action, format, or tone.");
        if (request.Action != AiAssistantAction.Ask && !string.IsNullOrEmpty(request.Prompt))
            throw new ArgumentException("Only the Ask action accepts a custom prompt.");
        if (request.Action == AiAssistantAction.Ask && string.IsNullOrWhiteSpace(request.Prompt))
            throw new ArgumentException("Ask requires a prompt.");
        if (request.SourceText is null || request.SourceText.Length > 50000 || request.Prompt?.Length > 4000)
            throw new ArgumentException("The AI assistant request exceeds the supported size.");
        if (request.Action != AiAssistantAction.Ask && string.IsNullOrWhiteSpace(request.SourceText))
            throw new ArgumentException("This assistant action requires non-empty field content.");

        var prompt = AiAssistantPrompts.Build(request, targetLanguage);
        var chatSettings = (ChatCompletionProviderSettings)settings.ProviderSettings!;
        var inputTokenLimit = Math.Max(256, chatSettings.MaxInputTokens - Math.Min(chatSettings.MaxOutputTokens, 1024));
        if ((prompt.SystemInstruction.Length + prompt.SourceText.Length + 3) / 4 > inputTokenLimit)
            throw new ArgumentException("The AI assistant request exceeds the configured provider input token limit.");

        return await translationClient.GenerateAsync(prompt.SystemInstruction, prompt.SourceText, settings, cancellationToken);
    }
}
