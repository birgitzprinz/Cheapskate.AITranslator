using System.Collections;
using System.Text.Json;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAccess;
using EPiServer.Security;
using EPiServer.SpecializedProperties;
using EPiServer.VisualBuilder;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Microsoft.Extensions.Logging;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationJobProcessor
{
    private readonly AiTranslationJobStore _store;
    private readonly IAiTranslationSettingsService _settingsService;
    private readonly IAiTranslationClient _translationClient;
    private readonly IContentRepository _contentRepository;
    private readonly ProjectRepository _projectRepository;
    private readonly ILogger<AiTranslationJobProcessor> _logger;

    public AiTranslationJobProcessor(
        AiTranslationJobStore store,
        IAiTranslationSettingsService settingsService,
        IAiTranslationClient translationClient,
        IContentRepository contentRepository,
        ProjectRepository projectRepository,
        ILogger<AiTranslationJobProcessor> logger)
    {
        _store = store;
        _settingsService = settingsService;
        _translationClient = translationClient;
        _contentRepository = contentRepository;
        _projectRepository = projectRepository;
        _logger = logger;
    }

    [AutomaticRetry(
        Attempts = 10,
        OnAttemptsExceeded = AttemptsExceededAction.Fail,
        ExceptOn = new[] { typeof(AiTranslationQuotaExceededException) })]
    [DisableConcurrentExecution("ai-translation-{0}", 1800)]
    public async Task ExecuteAsync(
        string jobId,
        string pageId,
        string sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Starting Hangfire AI translation job {JobId} for page {PageId}, source language {SourceLanguage}, target language {TargetLanguage}",
            jobId,
            pageId,
            sourceLanguage,
            targetLanguage);
        _store.Update(jobId, record =>
        {
            record.State = TranslationJobState.Running;
            record.Error = null;
        });

        try
        {
            var settings = _settingsService.Get();
            if (!settings.Enabled || !settings.IsConfigured)
                throw new InvalidOperationException("AI translation is not configured.");

            var record = _store.Load(jobId);
            var payload = _store.LoadPayload(record);
            await TranslateBatchesAsync(jobId, record, payload, settings, cancellationToken);

            record = _store.Load(jobId);
            payload = _store.LoadPayload(record);
            ApplyTranslations(jobId, record, payload);

            _store.Update(jobId, completedRecord =>
            {
                completedRecord.State = TranslationJobState.Completed;
                completedRecord.Translated = completedRecord.Total;
                completedRecord.Completed = completedRecord.Total;
                completedRecord.Error = null;
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AI translation job {JobId} failed", jobId);
            throw;
        }
    }

    private async Task TranslateBatchesAsync(
        string jobId,
        AiTranslationJobRecord record,
        AiTranslationJobPayload payload,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken)
    {
        var unresolved = payload.Items
            .Where(item => !item.TranslationCompleted)
            .Select(item => item.ToWorkItem(jobId))
            .ToList();
        var batches = await BuildBatchesAsync(unresolved, settings, cancellationToken);
        foreach (var batch in batches)
        {
            _logger.LogInformation("AI translation batch started: {ItemCount} items", batch.Count);
            var translations = await _translationClient.TranslateAsync(batch, settings, cancellationToken);

            foreach (var item in batch)
            {
                var persisted = payload.Items.FirstOrDefault(candidate =>
                    !candidate.TranslationCompleted
                    && candidate.ContentLink.Equals(item.ContentLink.ToString(), StringComparison.OrdinalIgnoreCase)
                    && candidate.PropertyName.Equals(item.PropertyName, StringComparison.Ordinal));

                if (persisted == null)
                    throw new InvalidOperationException("A translated item could not be matched to its persisted job payload.");

                if (translations.TryGetValue(item.PropertyName + "|" + item.ContentLink, out var translated))
                {
                    persisted.Translation = translated;
                }
                else
                {
                    persisted.Applied = true;
                    _logger.LogInformation(
                        "AI translation result missing: content {ContentLink}, language {Language}, property {PropertyName}",
                        item.ContentLink,
                        item.Language,
                        item.PropertyName);
                }

                persisted.TranslationCompleted = true;
            }

            _store.SavePayload(jobId, record, payload);
        }
    }

    private void ApplyTranslations(string jobId, AiTranslationJobRecord record, AiTranslationJobPayload payload)
    {
        var groups = payload.Items
            .Where(item => item.TranslationCompleted && !item.Applied && item.Translation != null)
            .GroupBy(item =>
            {
                var workItem = item.ToWorkItem(jobId);
                return new ContentLanguageKey(
                    workItem.ContentLink.ToReferenceWithoutVersion(),
                    workItem.Language.ToUpperInvariant());
            })
            .ToList();

        foreach (var group in groups)
        {
            var groupItems = group.ToList();
            var firstItem = groupItems[0].ToWorkItem(jobId);
            try
            {
                IContent? targetBranch = null;
                try
                {
                    targetBranch = _contentRepository.Get<IContent>(
                        firstItem.ContentLink,
                        new LanguageSelector(firstItem.Language));
                }
                catch (ContentNotFoundException ex)
                {
                    _logger.LogDebug(
                        ex,
                        "Target language branch was not found for content {ContentLink}, language {Language}; checking available branches",
                        firstItem.ContentLink,
                        firstItem.Language);
                }

                targetBranch ??= _contentRepository.GetLanguageBranches<IContent>(firstItem.ContentLink)
                    .FirstOrDefault(branch => branch is ILocalizable localizable
                        && localizable.Language.Name.Equals(firstItem.Language, StringComparison.OrdinalIgnoreCase));

                if (targetBranch == null)
                {
                    _logger.LogWarning(
                        "AI translation result not applied: target language branch was not found for content {ContentLink}, language {Language}",
                        firstItem.ContentLink,
                        firstItem.Language);
                    MarkApplied(jobId, record, payload, groupItems);
                    continue;
                }

                var content = GetWritableClone(targetBranch);
                var modified = false;
                foreach (var persistedItem in groupItems)
                {
                    var item = persistedItem.ToWorkItem(jobId);
                    var isContentName = item.PropertyName == AiTranslationPropertyNames.ContentName;

                    try
                    {
                        if (isContentName)
                        {
                            content.Name = persistedItem.Translation!;
                        }
                        else if (!TryApplyTranslation(content, item.PropertyName, persistedItem.Translation!))
                        {
                            _logger.LogInformation(
                                "AI translation result not applied: property path could not be resolved, {PropertyName}",
                                item.PropertyName);
                            continue;
                        }
                        modified = true;
                        _logger.LogInformation(
                            "AI translation result applied: content {ContentLink}, language {Language}, property {PropertyName}",
                            item.ContentLink,
                            item.Language,
                            item.PropertyName);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "AI translation result failed for content {ContentLink}, language {Language}, property {PropertyName}; continuing with remaining properties",
                            item.ContentLink,
                            item.Language,
                            item.PropertyName);
                    }
                }

                if (!modified)
                {
                    MarkApplied(jobId, record, payload, groupItems);
                    continue;
                }

                var savedContentLink = _contentRepository.Save(content, SaveAction.Save, AccessLevel.NoAccess);
                var projectId = groupItems
                    .Select(item => item.ProjectId)
                    .FirstOrDefault(id => id.HasValue);
                if (projectId.HasValue)
                {
                    ProjectItemHelper.SaveDraft(
                        _projectRepository,
                        projectId.Value,
                        _contentRepository.Get<IContent>(savedContentLink));
                }

                MarkApplied(jobId, record, payload, groupItems);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "AI translation result failed for content {ContentLink}, language {Language}; the job will be retried",
                    firstItem.ContentLink,
                    firstItem.Language);
                throw;
            }
        }
    }

    private void MarkApplied(
        string jobId,
        AiTranslationJobRecord record,
        AiTranslationJobPayload payload,
        IReadOnlyCollection<AiTranslationJobItem> items)
    {
        foreach (var item in items)
            item.Applied = true;

        _store.SavePayload(jobId, record, payload);
    }

    private static bool TryApplyTranslation(IContent content, string propertyPath, string translated)
    {
        var pathParts = ParsePropertyPath(propertyPath);
        if (pathParts.Count == 0)
            return false;

        object? current = content;
        var currentAllowsListValue = false;
        var containingProperties = new List<PropertyData>();
        for (var index = 0; index < pathParts.Count; index++)
        {
            var part = pathParts[index];
            var isLast = index == pathParts.Count - 1;
            if (part[0] == '[')
            {
                if (!int.TryParse(part.AsSpan(1, part.Length - 2), out var listIndex) || listIndex < 0)
                    return false;

                if (current is ContentArea contentArea)
                {
                    if (isLast || listIndex >= contentArea.Items.Count)
                        return false;

                    current = contentArea.Items[listIndex];
                    currentAllowsListValue = false;
                    continue;
                }

                if (!ListValueAccessor.TryCreate(current, out var list) || listIndex >= list!.Count)
                    return false;

                if (isLast)
                {
                    if (!currentAllowsListValue
                        || list.IsReadOnly
                        || !TryCreateTranslatedValue(list.Get(listIndex), translated, out var listValue))
                    {
                        return false;
                    }

                    list.Set(listIndex, listValue);
                    MarkPropertiesModified(containingProperties);
                    return true;
                }

                current = list.Get(listIndex);
                currentAllowsListValue = ListValueAccessor.TryCreate(current, out _);
                continue;
            }

            if (current is ExperienceData experienceData
                && part.Equals(nameof(ExperienceData.UnstructuredData), StringComparison.Ordinal))
            {
                if ((!ReferenceEquals(experienceData, content) && experienceData.ContentLink.ID != 0)
                    || experienceData.UnstructuredData == null)
                    return false;

                current = experienceData.UnstructuredData;
                currentAllowsListValue = false;
                continue;
            }

            if (current is ContentAreaItem contentAreaItem)
            {
                if (!part.Equals(nameof(ContentAreaItem.InlineBlock), StringComparison.Ordinal)
                    || contentAreaItem.InlineBlock == null)
                {
                    return false;
                }

                current = contentAreaItem.InlineBlock;
                currentAllowsListValue = false;
                continue;
            }

            if (current is PropertyData propertyData)
            {
                if (!part.Equals("Value", StringComparison.Ordinal)
                    || propertyData.IsMetaData
                    || propertyData.IsReadOnly
                    || (!isLast
                        && !propertyData.IsLanguageSpecific
                        && !LocalNestedContainer.IsContainer(propertyData.Value)))
                {
                    return false;
                }

                containingProperties.Add(propertyData);
                currentAllowsListValue = true;
                if (isLast)
                {
                    if (!TryCreateTranslatedValue(propertyData.Value, translated, out var propertyValue))
                        return false;

                    propertyData.Value = propertyValue;
                    MarkPropertiesModified(containingProperties);
                    return true;
                }

                current = propertyData.Value;
                continue;
            }

            if (current is IContent || current is BlockData)
            {
                if (current is IContent nestedContent
                    && !ReferenceEquals(nestedContent, content)
                    && nestedContent.ContentLink.ID != 0)
                {
                    return false;
                }

                var properties = current is IContent contentValue
                    ? contentValue.Property
                    : ((BlockData)current).Property;
                var property = properties?[part];
                var isLocalNestedPath = !isLast && LocalNestedContainer.IsContainer(property?.Value);
                var requiresCultureSpecific = current is IContent contentData
                    && contentData.ContentLink.ID != 0;
                if (property == null
                    || ((requiresCultureSpecific || !isLast)
                        && !property.IsLanguageSpecific
                        && !isLocalNestedPath)
                    || property.IsMetaData
                    || property.IsReadOnly)
                {
                    return false;
                }

                containingProperties.Add(property);
                currentAllowsListValue = true;
                if (isLast)
                {
                    if (!TryCreateTranslatedValue(property.Value, translated, out var cmsPropertyValue))
                        return false;

                    property.Value = cmsPropertyValue;
                    MarkPropertiesModified(containingProperties);
                    return true;
                }

                current = property.Value;
                continue;
            }

            if (current == null)
                return false;

            var clrProperty = current.GetType().GetProperty(
                part,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            if (clrProperty?.GetMethod?.IsPublic != true)
                return false;

            if (!isLast)
            {
                var clrValue = clrProperty.GetValue(current);
                if (HasSelectionAttribute(clrProperty))
                {
                    return false;
                }

                current = clrValue;
                currentAllowsListValue = true;
                continue;
            }

            if (clrProperty.SetMethod?.IsPublic != true || HasSelectionAttribute(clrProperty))
                return false;

            if (!TryCreateTranslatedValue(clrProperty.GetValue(current), translated, out var clrPropertyValue))
                return false;

            clrProperty.SetValue(current, clrPropertyValue);
            MarkPropertiesModified(containingProperties);
            return true;
        }

        return false;
    }

    private static bool TryCreateTranslatedValue(object? value, string translated, out object? translatedValue)
    {
        if (value is XhtmlString)
        {
            translatedValue = new XhtmlString(translated);
            return true;
        }

        translatedValue = value is string ? translated : null;
        return value is string;
    }

    private static void MarkPropertiesModified(IEnumerable<PropertyData> properties)
    {
        foreach (var property in properties)
            property.IsModified = true;
    }

    private static List<string> ParsePropertyPath(string propertyPath)
    {
        var parts = new List<string>();
        var start = 0;
        for (var index = 0; index < propertyPath.Length; index++)
        {
            if (propertyPath[index] == '.')
            {
                if (index > start)
                    parts.Add(propertyPath[start..index]);
                start = index + 1;
                continue;
            }

            if (propertyPath[index] != '[')
                continue;

            if (index > start)
                parts.Add(propertyPath[start..index]);

            var closingBracket = propertyPath.IndexOf(']', index);
            if (closingBracket < 0)
                return [];

            parts.Add(propertyPath[index..(closingBracket + 1)]);
            index = closingBracket;
            start = index + 1;
        }

        if (start < propertyPath.Length)
            parts.Add(propertyPath[start..]);

        return parts;
    }

    private static bool HasSelectionAttribute(System.Reflection.PropertyInfo property) =>
        property.GetCustomAttributes(inherit: true)
            .Any(attribute =>
            {
                var name = attribute.GetType().Name;
                return name.Equals("SelectOneAttribute", StringComparison.Ordinal)
                    || name.Equals("SelectManyAttribute", StringComparison.Ordinal);
            });

    private static async Task<IReadOnlyList<IReadOnlyList<TranslationWorkItem>>> BuildBatchesAsync(
        IReadOnlyCollection<TranslationWorkItem> items,
        AiTranslationRuntimeSettings settings,
        CancellationToken cancellationToken)
    {
        if (!settings.ConserveApiCalls)
            return items.Select(item => (IReadOnlyList<TranslationWorkItem>)new[] { item }).ToList();

        if (settings.ProviderId == AiTranslationProviderIds.AzureTranslator)
            return BuildAzureBatches(items);

        if (settings.ProviderId == AiTranslationProviderIds.DeepLFree)
            return await DeepLRequestBatcher.BuildBatchesAsync(items, cancellationToken);

        if (settings.UsesChatCompletionApi)
            return BuildChatCompletionBatches(items, settings);

        return items.Select(item => (IReadOnlyList<TranslationWorkItem>)new[] { item }).ToList();
    }

    private static IReadOnlyList<IReadOnlyList<TranslationWorkItem>> BuildAzureBatches(
        IReadOnlyCollection<TranslationWorkItem> items)
    {
        const int maxRequestCharacters = 50_000;
        const int maxTextEntries = 1_000;
        var batches = new List<IReadOnlyList<TranslationWorkItem>>();
        var current = new List<TranslationWorkItem>();
        var currentCharacters = 0;

        foreach (var item in items)
        {
            if (item.SourceText.Length > maxRequestCharacters)
                throw new InvalidOperationException(
                    $"Azure Translator cannot translate property '{item.PropertyName}' because it exceeds the {maxRequestCharacters:N0}-character request limit.");

            if (current.Count > 0
                && (current.Count >= maxTextEntries || currentCharacters + item.SourceText.Length > maxRequestCharacters))
            {
                batches.Add(current);
                current = new List<TranslationWorkItem>();
                currentCharacters = 0;
            }

            current.Add(item);
            currentCharacters += item.SourceText.Length;
        }

        if (current.Count > 0)
            batches.Add(current);
        return batches;
    }

    private static IReadOnlyList<IReadOnlyList<TranslationWorkItem>> BuildChatCompletionBatches(
        IReadOnlyCollection<TranslationWorkItem> items,
        AiTranslationRuntimeSettings settings)
    {
        var chatSettings = settings.ProviderSettings as ChatCompletionProviderSettings
            ?? throw new InvalidOperationException($"Chat-completion settings for '{settings.ProviderId}' are missing.");
        var batches = new List<IReadOnlyList<TranslationWorkItem>>();
        var current = new List<TranslationWorkItem>();
        var inputLimit = Math.Max(256, chatSettings.MaxInputTokens - Math.Min(chatSettings.MaxOutputTokens, 1024));
        var currentTokens = 0;
        var currentOutputTokens = 0;
        foreach (var item in items)
        {
            var itemTokens = Math.Max(1, (item.SourceText.Length + 3) / 4) + 32;
            var outputTokens = Math.Max(1, (item.SourceText.Length + 3) / 4) * 2 + 64;
            if (current.Count > 0
                && (EstimateInputTokens(current.Append(item), item.Language) > inputLimit
                    || currentOutputTokens + outputTokens > chatSettings.MaxOutputTokens))
            {
                batches.Add(current);
                current = new List<TranslationWorkItem>();
                currentTokens = 0;
                currentOutputTokens = 0;
            }

            var boundedSource = item.SourceText;
            var remainingInputTokens = Math.Max(32, inputLimit - currentTokens - 24);
            var remainingOutputTokens = Math.Max(32, chatSettings.MaxOutputTokens - currentOutputTokens - 16);
            var sourceTokenLimit = Math.Min(remainingInputTokens, remainingOutputTokens);
            if ((boundedSource.Length + 3) / 4 > sourceTokenLimit)
                boundedSource = boundedSource[..Math.Min(boundedSource.Length, sourceTokenLimit * 4)];

            var candidate = item with { SourceText = boundedSource };
            while (boundedSource.Length > 0
                && EstimateInputTokens(current.Append(candidate), item.Language) > inputLimit)
            {
                boundedSource = boundedSource[..Math.Max(0, boundedSource.Length - 256)];
                candidate = item with { SourceText = boundedSource };
            }

            var boundedItemTokens = Math.Max(1, (boundedSource.Length + 3) / 4) + 32;
            var boundedOutputTokens = Math.Max(1, (boundedSource.Length + 3) / 4) * 2 + 64;
            current.Add(candidate);
            currentTokens += boundedItemTokens;
            currentOutputTokens += boundedOutputTokens;
        }

        if (current.Count > 0)
            batches.Add(current);
        return batches;
    }

    private static int EstimateInputTokens(IEnumerable<TranslationWorkItem> items, string language)
    {
        var entries = items.Select(item => new { id = item.PropertyName + "|" + item.ContentLink, text = item.SourceText });
        var prompt = TranslationPrompts.BuildChatCompletionPrompt(
            language,
            items.FirstOrDefault()?.Tone ?? TranslationTone.Neutral,
            JsonSerializer.Serialize(entries));
        return (prompt.Length + 3) / 4;
    }

    private static IContent GetWritableClone(IContent content)
    {
        var method = WritableCloneMethodResolver.Resolve(content.GetType(), typeof(object))
            ?? throw new InvalidOperationException($"Content type '{content.GetType().FullName}' does not support writable cloning.");
        return method.Invoke(content, null) as IContent
            ?? throw new InvalidOperationException($"Content type '{content.GetType().FullName}' returned no writable clone.");
    }

    private sealed record ContentLanguageKey(ContentReference ContentLink, string Language);
}

public sealed class AiTranslationJobTerminalFailureFilter : IApplyStateFilter
{
    private readonly AiTranslationJobStore _store;

    public AiTranslationJobTerminalFailureFilter(AiTranslationJobStore store)
    {
        _store = store;
    }

    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        if (context.BackgroundJob.Job.Type != typeof(AiTranslationJobProcessor)
            || context.BackgroundJob.Job.Args.Count == 0
            || context.BackgroundJob.Job.Args[0] is not string jobId)
        {
            return;
        }

        if (context.NewState is FailedState failedState)
            _store.MarkFailed(jobId, failedState.Exception.Message);
        else if (context.NewState is SucceededState)
            _store.ClearPayload(jobId);
    }

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction) { }
}
