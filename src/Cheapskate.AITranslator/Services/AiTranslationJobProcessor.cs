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
        if (propertyPath.Contains('.', StringComparison.Ordinal)
            || propertyPath.Contains('[', StringComparison.Ordinal))
        {
            return TrySetNestedValue(content, propertyPath, translated);
        }

        if (!TryGetProperty(content, propertyPath, out var property) || property.IsReadOnly)
            return false;

        property.Value = property.Value is XhtmlString ? new XhtmlString(translated) : translated;
        property.IsModified = true;
        return property.IsModified;
    }

    private static bool TryGetProperty(IContent content, string propertyPath, out PropertyData property)
    {
        property = null!;
        var pathParts = propertyPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (pathParts.Length == 0)
            return false;

        object current = content;
        for (var index = 0; index < pathParts.Length; index++)
        {
            var pathPart = pathParts[index];
            var itemIndexStart = pathPart.IndexOf('[', StringComparison.Ordinal);
            var propertyName = itemIndexStart >= 0 ? pathPart[..itemIndexStart] : pathPart;
            var itemIndex = ParseItemIndex(pathPart, itemIndexStart);

            if (current is ContentAreaItem contentAreaItem)
            {
                if (!propertyName.Equals(nameof(ContentAreaItem.InlineBlock), StringComparison.Ordinal)
                    || itemIndex >= 0
                    || contentAreaItem.InlineBlock == null)
                {
                    return false;
                }

                current = contentAreaItem.InlineBlock;
                continue;
            }

            if (current is ExperienceData experienceData
                && propertyName.Equals(nameof(ExperienceData.UnstructuredData), StringComparison.Ordinal))
            {
                var unstructuredData = experienceData.UnstructuredData;
                if (unstructuredData == null)
                    return false;

                current = unstructuredData;
                if (itemIndex >= 0)
                {
                    if (itemIndex >= unstructuredData.Items.Count)
                        return false;

                    current = unstructuredData.Items[itemIndex];
                }

                continue;
            }

            var properties = current switch
            {
                IContent contentValue => contentValue.Property,
                BlockData blockValue => blockValue.Property,
                _ => null
            };
            if (properties == null)
                return false;

            var currentProperty = properties[propertyName];
            if (currentProperty == null
                || !currentProperty.IsLanguageSpecific
                || currentProperty.IsMetaData
                || currentProperty.IsReadOnly)
                return false;

            if (index == pathParts.Length - 1 && itemIndex < 0)
            {
                property = currentProperty;
                return true;
            }

            current = currentProperty.Value!;
            if (itemIndex >= 0 && !TryGetIndexedValue(current, itemIndex, out current))
                return false;
        }

        return false;
    }

    private static bool TrySetNestedValue(IContent content, string propertyPath, string translated)
    {
        var pathParts = propertyPath.Split('.', StringSplitOptions.RemoveEmptyEntries);
        object current = content;
        PropertyData? rootProperty = null;
        for (var index = 0; index < pathParts.Length; index++)
        {
            var pathPart = pathParts[index];
            var itemIndexStart = pathPart.IndexOf('[', StringComparison.Ordinal);
            var propertyName = itemIndexStart >= 0 ? pathPart[..itemIndexStart] : pathPart;
            var itemIndex = ParseItemIndex(pathPart, itemIndexStart);
            var isLast = index == pathParts.Length - 1;

            if (current is ContentAreaItem contentAreaItem)
            {
                if (!propertyName.Equals(nameof(ContentAreaItem.InlineBlock), StringComparison.Ordinal)
                    || itemIndex >= 0
                    || contentAreaItem.InlineBlock == null)
                {
                    return false;
                }

                current = contentAreaItem.InlineBlock;
                continue;
            }

            if (current is ExperienceData experienceData
                && propertyName.Equals(nameof(ExperienceData.UnstructuredData), StringComparison.Ordinal))
            {
                if (experienceData.UnstructuredData == null)
                    return false;

                current = experienceData.UnstructuredData;
                if (itemIndex >= 0 && !TryGetIndexedValue(current, itemIndex, out current))
                    return false;

                continue;
            }

            if (itemIndex >= 0 && string.IsNullOrEmpty(propertyName))
            {
                if (isLast && current is IList indexedList && itemIndex < indexedList.Count)
                {
                    indexedList[itemIndex] = translated;
                    return MarkRootPropertyChanged(rootProperty);
                }

                if (!TryGetIndexedValue(current, itemIndex, out current))
                    return false;

                continue;
            }

            var properties = current switch
            {
                IContent contentValue => contentValue.Property,
                BlockData blockValue => blockValue.Property,
                _ => null
            };
            if (properties == null)
            {
                if (isLast && current is LinkItem linkItem)
                {
                    var linkProperty = typeof(LinkItem).GetProperty(propertyName);
                    if (linkProperty?.CanWrite != true)
                        return false;

                    linkProperty.SetValue(linkItem, translated);
                    return MarkRootPropertyChanged(rootProperty);
                }

                return false;
            }

            var currentProperty = properties[propertyName];
            if (currentProperty == null
                || !currentProperty.IsLanguageSpecific
                || currentProperty.IsMetaData
                || currentProperty.IsReadOnly)
                return false;

            rootProperty ??= currentProperty;
            current = currentProperty.Value!;
            if (isLast && itemIndex < 0)
            {
                currentProperty.Value = currentProperty.Value is XhtmlString
                    ? new XhtmlString(translated)
                    : translated;
                currentProperty.IsModified = true;
                return MarkRootPropertyChanged(rootProperty);
            }

            if (isLast && itemIndex >= 0 && current is IList list && itemIndex < list.Count)
            {
                list[itemIndex] = translated;
                return MarkRootPropertyChanged(rootProperty);
            }

            if (itemIndex >= 0 && !TryGetIndexedValue(current, itemIndex, out current))
                return false;
        }

        return false;
    }

    private static bool MarkRootPropertyChanged(PropertyData? rootProperty)
    {
        if (rootProperty == null)
            return true;

        rootProperty.IsModified = true;
        return rootProperty.IsModified;
    }

    private static bool TryGetIndexedValue(object? value, int index, out object current)
    {
        current = null!;
        if (value is ContentArea contentArea)
        {
            if (index < 0 || index >= contentArea.Items.Count)
                return false;

            current = contentArea.Items[index];
            return true;
        }

        if (value is IList list && index >= 0 && index < list.Count)
        {
            current = list[index]!;
            return current != null;
        }

        if (value is IEnumerable enumerable)
        {
            current = enumerable.Cast<object?>().ElementAtOrDefault(index)!;
            return current != null;
        }

        return false;
    }

    private static int ParseItemIndex(string pathPart, int itemIndexStart)
    {
        if (itemIndexStart < 0
            || !pathPart.EndsWith("]", StringComparison.Ordinal)
            || !int.TryParse(pathPart[(itemIndexStart + 1)..^1], out var itemIndex))
        {
            return -1;
        }

        return itemIndex;
    }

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
        var method = content.GetType().GetMethod("CreateWritableClone", Type.EmptyTypes)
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
