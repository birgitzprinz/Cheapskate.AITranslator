using System.Collections;
using System.Globalization;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAccess;
using EPiServer.Security;
using EPiServer.SpecializedProperties;
using EPiServer.VisualBuilder;
using Microsoft.Extensions.Logging;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public class LanguageVersionCreationService : ILanguageVersionCreationService
{
    private const string CommerceCatalogContentBaseTypeName = "EPiServer.Commerce.Catalog.ContentTypes.CatalogContentBase";
    private const string CommerceCatalogSkipReason = "Commerce catalog language versions are managed by Commerce and are not created by this tool.";

    private readonly IContentRepository _contentRepository;
    private readonly IContentTypeRepository _contentTypeRepository;
    private readonly IContentVersionRepository _contentVersionRepository;
    private readonly ILanguageBranchRepository _languageBranchRepository;
    private readonly ProjectRepository _projectRepository;
    private readonly IAiTranslationSettingsService _translationSettings;
    private readonly ITranslationJobQueue _translationJobs;
    private readonly ILogger<LanguageVersionCreationService> _logger;

    public LanguageVersionCreationService(
        IContentRepository contentRepository,
        IContentTypeRepository contentTypeRepository,
        IContentVersionRepository contentVersionRepository,
        ILanguageBranchRepository languageBranchRepository,
        ProjectRepository projectRepository,
        ILogger<LanguageVersionCreationService> logger,
        IAiTranslationSettingsService translationSettings,
        ITranslationJobQueue translationJobs)
    {
        _contentRepository = contentRepository ?? throw new ArgumentNullException(nameof(contentRepository));
        _contentTypeRepository = contentTypeRepository ?? throw new ArgumentNullException(nameof(contentTypeRepository));
        _contentVersionRepository = contentVersionRepository ?? throw new ArgumentNullException(nameof(contentVersionRepository));
        _languageBranchRepository = languageBranchRepository ?? throw new ArgumentNullException(nameof(languageBranchRepository));
        _projectRepository = projectRepository ?? throw new ArgumentNullException(nameof(projectRepository));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _translationSettings = translationSettings ?? throw new ArgumentNullException(nameof(translationSettings));
        _translationJobs = translationJobs ?? throw new ArgumentNullException(nameof(translationJobs));
    }

    // Cheap, single-lookup check used by the CMS toolbar command to decide whether to enable
    // itself. Deliberately avoids the heavier GetLanguageOptions (language branches + enabled
    // languages enumeration) so the button reacts instantly to selection changes.
    public bool IsContentLocalizable(ContentReference contentLink)
    {
        if (ContentReference.IsNullOrEmpty(contentLink))
            throw new ArgumentNullException(nameof(contentLink));

        var content = _contentRepository.Get<IContent>(contentLink);
        return content is ILocalizable
            && !IsCommerceCatalogContent(content)
            && !IsSysRoot(content);
    }

    public ContentLanguageOptionsResult GetLanguageOptions(ContentReference contentLink)
    {
        if (ContentReference.IsNullOrEmpty(contentLink))
            throw new ArgumentNullException(nameof(contentLink));

        var rootContent = _contentRepository.Get<IContent>(contentLink);
        if (rootContent is not ILocalizable
            || IsCommerceCatalogContent(rootContent)
            || IsSysRoot(rootContent))
        {
            throw new InvalidOperationException(
                "Language versions can only be created for localizable non-catalog content.");
        }

        var masterCulture = GetMasterCulture(rootContent);

        var existingBranches = _contentRepository.GetLanguageBranches<IContent>(contentLink)
            .Select(GetContentCulture)
            .Where(c => c != null)
            .Select(c => c!.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var enabledLanguages = _languageBranchRepository.ListEnabled().ToList();

        var languageOptions = enabledLanguages.Select(lb => new LanguageOptionDto
        {
            LanguageId = lb.LanguageID,
            Name = lb.Name,
            DisplayName = lb.Culture.DisplayName,
            ExistsOnContent = existingBranches.Contains(lb.LanguageID),
            IsMasterLanguage = lb.LanguageID.Equals(masterCulture.Name, StringComparison.OrdinalIgnoreCase)
        }).ToList();

        var aiSettings = _translationSettings.Get();
        return new ContentLanguageOptionsResult
        {
            ContentLink = contentLink,
            ContentName = rootContent.Name,
            MasterLanguage = masterCulture.Name,
            Languages = languageOptions,
            AiTranslationConfigured = aiSettings.Enabled && aiSettings.IsConfigured,
            Projects = _projectRepository.List()
                .OrderBy(project => project.Name, StringComparer.OrdinalIgnoreCase)
                .Select(project => new ProjectOptionDto { Id = project.ID, Name = project.Name })
                .ToList()
        };
    }

    public Task<LanguageVersionCreationResult> CreateLanguageVersionsAsync(
        LanguageVersionCreationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        if (ContentReference.IsNullOrEmpty(request.ContentLink))
            throw new ArgumentException("ContentLink cannot be null or empty", nameof(request));

        var result = new LanguageVersionCreationResult();
        var rootContent = GetMasterContentForCloning(request.ContentLink);
        if (rootContent is not ILocalizable || IsSysRoot(rootContent))
            throw new InvalidOperationException("Language versions can only be created for localizable content.");

        var masterCulture = GetMasterCulture(rootContent);
        var targetCultures = ResolveTargetCultures(request, masterCulture);
        if (targetCultures.Count == 0)
        {
            _logger.LogInformation("No target languages to create for content {ContentLink}", request.ContentLink);
            return Task.FromResult(result);
        }

        if (IsCommerceCatalogContent(rootContent))
        {
            var contentTypeName = _contentTypeRepository.Load(rootContent.ContentTypeID)?.Name ?? rootContent.GetType().Name;
            foreach (var targetCulture in targetCultures)
            {
                result.Items.Add(new LanguageVersionItemResult
                {
                    ContentLink = rootContent.ContentLink,
                    Name = rootContent.Name,
                    Language = targetCulture.Name,
                    ContentType = contentTypeName,
                    Status = LanguageCreationStatus.SkippedCatalogContent,
                    Reason = CommerceCatalogSkipReason
                });
            }

            _logger.LogInformation(
                "Commerce catalog content {ContentLink} was skipped for all target languages because language versions are managed by Commerce",
                rootContent.ContentLink);
            return Task.FromResult(result);
        }

        var project = ResolveProject(request, rootContent);
        if (project != null)
        {
            result.ProjectId = project.ID;
            result.ProjectName = project.Name;
        }

        foreach (var targetCulture in targetCultures)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            var visitedGuids = new HashSet<Guid>();
            var translationItems = new List<TranslationWorkItem>();
            ProcessNode(
                rootContent,
                targetCulture,
                visitedGuids,
                result,
                translationItems,
                request.IncludeLinkedContents,
                request.IncludeChildPages,
                request.UseAiTranslation,
                request.Tone,
                project?.ID);
            if (request.UseAiTranslation && translationItems.Count > 0)
            {
                result.TranslationJobIds.Add(_translationJobs.Enqueue(
                    translationItems,
                    rootContent.ContentLink.ID.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    masterCulture.Name,
                    targetCulture.Name));
            }
        }

        return Task.FromResult(result);
    }

    private void ProcessNode(
        IContent content,
        CultureInfo targetCulture,
        HashSet<Guid> visitedGuids,
        LanguageVersionCreationResult result,
        List<TranslationWorkItem> translationItems,
        bool includeLinkedContents,
        bool includeChildPages,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (content == null)
        {
            _logger.LogInformation("Language version node skipped: content is null for target language {Language}", targetCulture.Name);
            return;
        }

        if (content is not ILocalizable)
        {
            _logger.LogInformation(
                "Language version node skipped: content {ContentLink} ({ContentType}) is not localizable for target language {Language}",
                content.ContentLink,
                content.GetType().FullName,
                targetCulture.Name);
            return;
        }

        if (!visitedGuids.Add(content.ContentGuid))
        {
            // Already visited in this language run -> avoids infinite loops and duplicate creations
            _logger.LogInformation(
                "Language version node skipped: content {ContentLink} already visited for target language {Language}",
                content.ContentLink,
                targetCulture.Name);
            return;
        }

        var contentType = _contentTypeRepository.Load(content.ContentTypeID);
        var contentTypeName = contentType?.Name ?? content.GetType().Name;

        if (IsCommerceCatalogContent(content))
        {
            result.Items.Add(new LanguageVersionItemResult
            {
                ContentLink = content.ContentLink,
                Name = content.Name,
                Language = targetCulture.Name,
                ContentType = contentTypeName,
                Status = LanguageCreationStatus.SkippedCatalogContent,
                Reason = CommerceCatalogSkipReason
            });
            _logger.LogInformation(
                "Commerce catalog content {ContentLink} was skipped for target language {Language}",
                content.ContentLink,
                targetCulture.Name);
            return;
        }

        // Check if language branch already exists
        var existingBranches = _contentRepository.GetLanguageBranches<IContent>(content.ContentLink);
        var branchExists = existingBranches.Any(b =>
        {
            var culture = GetContentCulture(b);
            return culture != null && culture.Name.Equals(targetCulture.Name, StringComparison.OrdinalIgnoreCase);
        });

        if (branchExists)
        {
            result.Items.Add(new LanguageVersionItemResult
            {
                ContentLink = content.ContentLink,
                Name = content.Name,
                Language = targetCulture.Name,
                ContentType = contentTypeName,
                Status = LanguageCreationStatus.SkippedAlreadyExists,
                Reason = $"Language branch '{targetCulture.Name}' already exists"
            });
        }
        else
        {
            try
            {
                // Create draft language branch (CheckedOut status, not published)
                var createdBranch = _contentRepository.CreateLanguageBranch<IContent>(
                    content.ContentLink,
                    targetCulture);
                var newBranch = CreateWritableContentClone(createdBranch);

                // Copy the master values before the initial draft save. Translation jobs run later
                // and obtain a separate writable clone before updating individual properties.
                if (string.IsNullOrEmpty(newBranch.Name) && !string.IsNullOrEmpty(content.Name))
                    newBranch.Name = content.Name;
                var nodeTranslationItems = new List<TranslationWorkItem>();
                CopyLanguageSpecificProperties(content, newBranch, contentType, nodeTranslationItems, targetCulture, useAiTranslation, tone, projectId);
                var savedContentLink = _contentRepository.Save(newBranch, SaveAction.Save, AccessLevel.NoAccess);
                if (projectId.HasValue)
                    AddDraftToProject(projectId.Value, _contentRepository.Get<IContent>(savedContentLink));
                translationItems.AddRange(nodeTranslationItems);

                result.Items.Add(new LanguageVersionItemResult
                {
                    ContentLink = content.ContentLink,
                    Name = newBranch.Name,
                    Language = targetCulture.Name,
                    ContentType = contentTypeName,
                    Status = LanguageCreationStatus.CreatedDraft
                });

                _logger.LogInformation(
                    "Created draft language branch '{Language}' for {ContentType} '{Name}' ({ContentLink})",
                    targetCulture.Name,
                    contentTypeName,
                    newBranch.Name,
                    content.ContentLink);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to create language branch '{Language}' for {ContentType} '{Name}' ({ContentLink})",
                    targetCulture.Name,
                    contentTypeName,
                    content.Name,
                    content.ContentLink);

                result.Items.Add(new LanguageVersionItemResult
                {
                    ContentLink = content.ContentLink,
                    Name = content.Name,
                    Language = targetCulture.Name,
                    ContentType = contentTypeName,
                    Status = LanguageCreationStatus.Failed,
                    Reason = ex.Message
                });
            }
        }

        if (includeLinkedContents)
        {
            // Recursively traverse ContentAreas to find linked child and shared content.
            TraverseContentAreas(content, targetCulture, visitedGuids, result, translationItems, includeLinkedContents, includeChildPages, useAiTranslation, tone, projectId);
        }
        if (includeChildPages)
            TraverseChildPages(content, targetCulture, visitedGuids, result, translationItems, includeLinkedContents, includeChildPages, useAiTranslation, tone, projectId);
    }

    private void CopyLanguageSpecificProperties(
        IContent masterContent,
        IContent targetContent,
        ContentType? contentType,
        List<TranslationWorkItem> translationItems,
        CultureInfo targetCulture,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (contentType == null || masterContent.Property == null || targetContent.Property == null)
            return;

        // Copy Name if target name is empty or needs initializing
        if (string.IsNullOrEmpty(targetContent.Name) && !string.IsNullOrEmpty(masterContent.Name))
        {
            targetContent.Name = masterContent.Name;
        }

        if (useAiTranslation && !string.IsNullOrWhiteSpace(masterContent.Name))
        {
            translationItems.Add(new TranslationWorkItem(
                string.Empty,
                targetContent.ContentLink,
                targetCulture.Name,
                AiTranslationPropertyNames.ContentName,
                masterContent.Name,
                tone,
                projectId));
        }

        foreach (var targetProp in targetContent.Property.Where(property =>
                     !property.IsMetaData && !property.IsReadOnly))
        {
            var propertyDefinition = contentType.PropertyDefinitions.FirstOrDefault(definition =>
                definition.Name.Equals(targetProp.Name, StringComparison.OrdinalIgnoreCase));
            var selectionFactoryDetected = propertyDefinition != null
                && HasSelectionFactory(masterContent, propertyDefinition);
            var masterProp = masterContent.Property[targetProp.Name];
            _logger.LogInformation(
                "AI translation property inspection: content type {ContentType}, runtime type {RuntimeType}, property {PropertyName}, language specific {LanguageSpecific}, metadata {Metadata}, read-only {ReadOnly}, selection factory {SelectionFactory}, CLR attributes {Attributes}",
                contentType.Name,
                masterContent.GetType().FullName,
                targetProp.Name,
                targetProp.IsLanguageSpecific,
                targetProp.IsMetaData,
                targetProp.IsReadOnly,
                selectionFactoryDetected,
                GetPropertyAttributeNames(masterContent.GetType(), targetProp.Name));

            if (selectionFactoryDetected)
            {
                _logger.LogInformation("AI translation property skipped: {PropertyName}; selection factory detected", targetProp.Name);
            }

            if (masterProp == null)
            {
                if (!targetProp.IsLanguageSpecific)
                    targetProp.IsModified = false;
                _logger.LogInformation(
                    "AI translation property skipped: {PropertyName}; master property missing {MasterMissing}, target property missing {TargetMissing}, target read-only {TargetReadOnly}",
                    targetProp.Name,
                    masterProp == null,
                    false,
                    targetProp.IsReadOnly);
                continue;
            }

            if (!targetProp.IsLanguageSpecific && masterProp.Value is ContentArea)
            {
                // Shared ContentAreas are traversed from the master content after this
                // method; assigning one to a language branch would attempt to save it.
                targetProp.IsModified = false;
                _logger.LogInformation(
                    "Language-version property left unchanged: {PropertyName}; shared ContentArea links are traversed separately",
                    targetProp.Name);
                continue;
            }

            if (masterProp.Value == null)
            {
                if (!targetProp.IsLanguageSpecific)
                    targetProp.IsModified = false;
                _logger.LogInformation("AI translation property skipped: {PropertyName}; value is null", targetProp.Name);
                continue;
            }

            if (!targetProp.IsLanguageSpecific && !LocalNestedContainer.IsContainer(masterProp.Value))
            {
                targetProp.IsModified = false;
                _logger.LogInformation(
                    "AI translation property skipped: {PropertyName}; a non-culture-specific property is not a local nested container",
                    targetProp.Name);
                continue;
            }

            targetProp.Value = CloneMasterPropertyValue(masterProp.Value);
            if (useAiTranslation
                && !IsNotTranslatable(targetProp)
                && !IsExcludedProperty(targetContent, targetProp)
                && !selectionFactoryDetected)
            {
                QueueTranslatableValue(
                    targetProp.Value,
                    targetProp.Name,
                    targetContent.ContentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId);
            }
            else
            {
                _logger.LogInformation(
                    "AI translation property not queued: {PropertyName}; value type {ValueType}, selection factory {SelectionFactory}",
                    targetProp.Name,
                    masterProp.Value.GetType().FullName,
                    selectionFactoryDetected);
            }
        }

        if (useAiTranslation
            && targetContent is ExperienceData experienceData
            && experienceData.UnstructuredData != null)
        {
            CollectNestedTranslations(
                experienceData.UnstructuredData,
                nameof(ExperienceData.UnstructuredData),
                targetContent.ContentLink,
                targetCulture,
                translationItems,
                tone,
                projectId,
                canTranslateText: true,
                inspectModelProperties: true,
                allowNestedValues: true);
        }
    }

    private void QueueTranslatableValue(
        object? value,
        string propertyPath,
        ContentReference contentLink,
        CultureInfo targetCulture,
        List<TranslationWorkItem> translationItems,
        TranslationTone tone,
        int? projectId)
    {
        if (value is LinkItem linkItem)
        {
            QueueTranslatableValue(linkItem.Text, propertyPath + ".Text", contentLink, targetCulture, translationItems, tone, projectId);
            QueueTranslatableValue(linkItem.Title, propertyPath + ".Title", contentLink, targetCulture, translationItems, tone, projectId);
            return;
        }

        QueueTranslationIfEligible(value, propertyPath, contentLink, targetCulture, translationItems, tone, projectId);
        CollectNestedTranslations(
            value,
            propertyPath,
            contentLink,
            targetCulture,
            translationItems,
            tone,
            projectId,
            canTranslateText: true,
            inspectModelProperties: true,
            allowNestedValues: true);
    }

    private void CollectNestedTranslations(
        object? value,
        string propertyPath,
        ContentReference contentLink,
        CultureInfo targetCulture,
        List<TranslationWorkItem> translationItems,
        TranslationTone tone,
        int? projectId,
        bool canTranslateText,
        bool inspectModelProperties,
        bool allowNestedValues)
    {
        if (value == null || value is string || value is XhtmlString || !allowNestedValues)
            return;

        {
            if (value is PropertyData propertyData)
            {
                var propertyCanTranslate = canTranslateText
                    && !propertyData.IsMetaData
                    && !propertyData.IsReadOnly
                    && !IsNotTranslatable(propertyData);
                var nestedValue = propertyData.Value;
                var nestedPath = propertyPath + ".Value";
                if (propertyCanTranslate)
                {
                    QueueTranslationIfEligible(
                        nestedValue,
                        nestedPath,
                        contentLink,
                        targetCulture,
                        translationItems,
                        tone,
                        projectId);
                }

                CollectNestedTranslations(
                    nestedValue,
                    nestedPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId,
                    propertyCanTranslate,
                    inspectModelProperties: true,
                    allowNestedValues: propertyCanTranslate
                        && (propertyData.IsLanguageSpecific || LocalNestedContainer.IsContainer(nestedValue)));
                return;
            }

            if (value is ContentArea contentArea)
            {
                CollectContentAreaInlineBlockTranslations(
                    contentArea,
                    propertyPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId);
                return;
            }

            if (value is ExperienceData experienceData)
            {
                if (experienceData.UnstructuredData != null)
                {
                    CollectContentAreaInlineBlockTranslations(
                        experienceData.UnstructuredData,
                        propertyPath + ".UnstructuredData",
                        contentLink,
                        targetCulture,
                        translationItems,
                        tone,
                        projectId);
                }

                return;
            }

            if (ListValueAccessor.TryCreate(value, out var list))
            {
                for (var index = 0; index < list!.Count; index++)
                {
                    var item = list.Get(index);
                    var itemPath = $"{propertyPath}[{index}]";
                    if (canTranslateText)
                    {
                        QueueTranslationIfEligible(
                            item,
                            itemPath,
                            contentLink,
                            targetCulture,
                            translationItems,
                            tone,
                            projectId);
                    }

                    if (!TryGetTranslatableText(item, out _))
                    {
                        CollectNestedTranslations(
                            item,
                            itemPath,
                            contentLink,
                            targetCulture,
                            translationItems,
                            tone,
                            projectId,
                            canTranslateText,
                            inspectModelProperties: true,
                            allowNestedValues: true);
                    }
                }

                return;
            }

            if (value is IContent nestedContent)
            {
                if (nestedContent.ContentLink.ID != 0 || nestedContent.Property == null)
                    return;

                CollectNestedContentProperties(
                    nestedContent.Property,
                    nestedContent.GetType(),
                    propertyPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId,
                    canTranslateText);
                return;
            }

            if (value is BlockData block)
            {
                if (block.Property == null)
                    return;

                CollectNestedContentProperties(
                    block.Property,
                    block.GetType(),
                    propertyPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId,
                    canTranslateText);
                return;
            }

            if (!inspectModelProperties
                || value.GetType().IsPrimitive
                || value.GetType().IsEnum
                || value.GetType().IsValueType
                || value.GetType().Namespace?.StartsWith("System", StringComparison.Ordinal) == true
                || value.GetType().Namespace?.StartsWith("EPiServer", StringComparison.Ordinal) == true)
            {
                return;
            }

            foreach (var property in value.GetType().GetProperties(
                         System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
            {
                if (property.GetIndexParameters().Length != 0 || property.GetMethod?.IsPublic != true)
                    continue;

                var nestedValue = property.GetValue(value);
                if (nestedValue == null)
                    continue;

                var nestedPath = propertyPath + "." + property.Name;
                var isSelectionProperty = HasSelectionAttribute(property);
                var propertyCanTranslate = property.SetMethod?.IsPublic == true && !isSelectionProperty;
                if (propertyCanTranslate)
                {
                    QueueTranslationIfEligible(
                        nestedValue,
                        nestedPath,
                        contentLink,
                        targetCulture,
                        translationItems,
                        tone,
                        projectId);
                }

                CollectNestedTranslations(
                    nestedValue,
                    nestedPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId,
                    !isSelectionProperty,
                    inspectModelProperties: true,
                    allowNestedValues: !isSelectionProperty);
            }
        }
    }

    private void CollectNestedContentProperties(
        PropertyDataCollection properties,
        Type contentType,
        string propertyPath,
        ContentReference contentLink,
        CultureInfo targetCulture,
        List<TranslationWorkItem> translationItems,
        TranslationTone tone,
        int? projectId,
        bool canTranslateText)
    {
        foreach (var property in properties)
        {
            var nestedValue = property.Value;
            if (nestedValue == null)
                continue;

            var nestedPath = propertyPath + "." + property.Name;
            var isSelectionProperty = HasSelectionFactory(contentType, property.Name);
            var propertyCanTranslate = canTranslateText
                && !isSelectionProperty
                && !property.IsMetaData
                && !property.IsReadOnly
                && !IsNotTranslatable(property);
            if (propertyCanTranslate)
            {
                QueueTranslationIfEligible(
                    nestedValue,
                    nestedPath,
                    contentLink,
                    targetCulture,
                    translationItems,
                    tone,
                    projectId);
            }

            CollectNestedTranslations(
                nestedValue,
                nestedPath,
                contentLink,
                targetCulture,
                translationItems,
                tone,
                projectId,
                propertyCanTranslate,
                inspectModelProperties: true,
                allowNestedValues: propertyCanTranslate
                    && (property.IsLanguageSpecific || LocalNestedContainer.IsContainer(nestedValue)));
        }
    }

    private void QueueTranslationIfEligible(
        object? value,
        string propertyPath,
        ContentReference contentLink,
        CultureInfo targetCulture,
        List<TranslationWorkItem> translationItems,
        TranslationTone tone,
        int? projectId)
    {
        if (!TryGetTranslatableText(value, out var sourceText)
            || IsUrl(sourceText)
            || translationItems.Any(item =>
                item.ContentLink == contentLink
                && string.Equals(item.Language, targetCulture.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.PropertyName, propertyPath, StringComparison.Ordinal)
                && string.Equals(item.SourceText, sourceText, StringComparison.Ordinal)))
        {
            return;
        }

        translationItems.Add(new TranslationWorkItem(
            string.Empty,
            contentLink,
            targetCulture.Name,
            propertyPath,
            sourceText,
            tone,
            projectId));
        _logger.LogInformation("AI translation property queued: {PropertyPath}", propertyPath);
    }

    private void CollectContentAreaInlineBlockTranslations(
        ContentArea contentArea,
        string propertyPath,
        ContentReference contentLink,
        CultureInfo targetCulture,
        List<TranslationWorkItem> translationItems,
        TranslationTone tone,
        int? projectId)
    {
        if (contentArea.Items == null)
            return;

        for (var index = 0; index < contentArea.Items.Count; index++)
        {
            var item = contentArea.Items[index];
            if (item.InlineBlock is not BlockData inlineBlock)
                continue;

            var inlineBlockPath = $"{propertyPath}[{index}].InlineBlock";
            _logger.LogInformation(
                "AI translation inline block discovered: {PropertyPath}; block type {BlockType}",
                inlineBlockPath,
                inlineBlock.GetType().FullName);

            CollectNestedTranslations(
                inlineBlock,
                inlineBlockPath,
                contentLink,
                targetCulture,
                translationItems,
                tone,
                projectId,
                canTranslateText: true,
                inspectModelProperties: true,
                allowNestedValues: true);
        }
    }

    // Complex property types (XhtmlString, ContentArea, LinkItemCollection, etc.) are often
    // returned as read-only instances; Clone() alone preserves that read-only state, so
    // assigning it back throws "instance is read-only" later. Prefer CreateWritableClone()
    // (via EPiServer.Core.IReadOnly<T>, resolved by duck-typing since T varies per property).
    private static object CloneMasterPropertyValue(object value)
    {
        var type = value.GetType();

        if (ListValueAccessor.TryCreate(value, out var list))
        {
            return list!.CreateWritableCopy(item => item == null ? null : CloneListItem(item));
        }

        var isReadOnlyProperty = type.GetProperty("IsReadOnly");
        var createWritableCloneMethod = WritableCloneMethodResolver.Resolve(type, typeof(object));

        if (createWritableCloneMethod != null
            && (value is PropertyData or BlockData || isReadOnlyProperty?.GetValue(value) is true))
        {
            return createWritableCloneMethod.Invoke(value, null)!;
        }

        return value is ICloneable cloneable ? cloneable.Clone() : value;
    }

    private static object CloneListItem(object item)
    {
        var type = item.GetType();
        if (type.IsValueType || item is string)
            return item;

        var isReadOnlyProperty = type.GetProperty("IsReadOnly");
        var createWritableCloneMethod = WritableCloneMethodResolver.Resolve(type, typeof(object));
        if (createWritableCloneMethod != null
            && (item is PropertyData or BlockData || isReadOnlyProperty?.GetValue(item) is true))
        {
            return createWritableCloneMethod.Invoke(item, null)!;
        }

        if (item is ICloneable cloneable)
            return cloneable.Clone()!;

        var clone = typeof(object)
            .GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(item, null)!;

        foreach (var property in type.GetProperties(
                     System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length != 0
                || property.GetMethod?.IsPublic != true
                || property.SetMethod?.IsPublic != true)
            {
                continue;
            }

            var propertyValue = property.GetValue(item);
            if (propertyValue == null || propertyValue is string || propertyValue.GetType().IsValueType)
                continue;

            var clonedValue = ListValueAccessor.TryCreate(propertyValue, out _)
                ? CloneMasterPropertyValue(propertyValue)
                : propertyValue is XhtmlString or BlockData or PropertyData
                    ? CloneMasterPropertyValue(propertyValue)
                    : IsCustomModelType(propertyValue.GetType())
                        ? CloneListItem(propertyValue)
                        : propertyValue;
            property.SetValue(clone, clonedValue);
        }

        return clone;
    }

    private static bool IsCustomModelType(Type type) =>
        !type.IsPrimitive
        && !type.IsEnum
        && !type.IsValueType
        && type != typeof(string)
        && type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true
        && type.Namespace?.StartsWith("EPiServer", StringComparison.Ordinal) != true;

    private static IContent CreateWritableContentClone(IContent content)
    {
        var method = WritableCloneMethodResolver.Resolve(content.GetType(), typeof(object))
            ?? throw new InvalidOperationException($"Content type '{content.GetType().FullName}' does not support writable cloning.");
        return method.Invoke(content, null) as IContent
            ?? throw new InvalidOperationException($"Content type '{content.GetType().FullName}' returned no writable clone.");
    }

    // Clones must always come from the master language's PUBLISHED version, never from a
    // pending common draft, so translators start from approved content. Falls back to the
    // latest master-language draft only when nothing has been published yet.
    private IContent GetMasterContentForCloning(ContentReference contentLink)
    {
        var anyVersion = _contentRepository.Get<IContent>(contentLink, LanguageSelector.AutoDetect());
        return GetMasterContentForCloning(contentLink, anyVersion);
    }

    private IContent GetMasterContentForCloning(ContentReference contentLink, string masterLanguageName)
    {
        var anyVersion = _contentRepository.Get<IContent>(contentLink, new LanguageSelector(masterLanguageName));
        return GetMasterContentForCloning(contentLink, anyVersion);
    }

    private IContent GetMasterContentForCloning(ContentReference contentLink, IContent anyVersion)
    {
        if (anyVersion is not ILocalizable localizable || localizable.MasterLanguage == null)
            return anyVersion;

        var masterLanguageName = localizable.MasterLanguage.Name;
        var publishedVersion = _contentVersionRepository.LoadPublished(contentLink, masterLanguageName);
        if (publishedVersion != null)
        {
            return _contentRepository.Get<IContent>(publishedVersion.ContentLink);
        }

        return _contentRepository.Get<IContent>(contentLink, new LanguageSelector(masterLanguageName));
    }

    private void TraverseContentAreas(
        IContent content,
        CultureInfo targetCulture,
        HashSet<Guid> visitedGuids,
        LanguageVersionCreationResult result,
        List<TranslationWorkItem> translationItems,
        bool includeLinkedContents,
        bool includeChildPages,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (content.Property == null)
            return;

        foreach (var property in content.Property)
        {
            if (property.Value is ContentArea contentArea && contentArea.Items != null)
            {
                TraverseLinkedContentArea(
                    contentArea,
                    $"{content.GetType().Name}.{property.Name}",
                    content,
                    targetCulture,
                    visitedGuids,
                    result,
                    translationItems,
                    includeLinkedContents,
                    includeChildPages,
                    useAiTranslation,
                    tone,
                    projectId);
            }

            if (property.Value is BlockData block)
            {
                TraverseNestedBlockContentAreas(
                    block,
                    $"{content.GetType().Name}.{property.Name}",
                    content,
                    targetCulture,
                    visitedGuids,
                    result,
                    translationItems,
                    includeLinkedContents,
                    includeChildPages,
                    useAiTranslation,
                    tone,
                    projectId);
            }
        }
    }

    private void TraverseNestedBlockContentAreas(
        BlockData block,
        string propertyPath,
        IContent ownerContent,
        CultureInfo targetCulture,
        HashSet<Guid> visitedGuids,
        LanguageVersionCreationResult result,
        List<TranslationWorkItem> translationItems,
        bool includeLinkedContents,
        bool includeChildPages,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (block.Property == null)
            return;

        foreach (var property in block.Property)
        {
            var nestedPath = propertyPath + "." + property.Name;
            if (property.Value is ContentArea contentArea)
            {
                TraverseLinkedContentArea(
                    contentArea,
                    nestedPath,
                    ownerContent,
                    targetCulture,
                    visitedGuids,
                    result,
                    translationItems,
                    includeLinkedContents,
                    includeChildPages,
                    useAiTranslation,
                    tone,
                    projectId);
            }
            else if (property.Value is BlockData nestedBlock)
            {
                TraverseNestedBlockContentAreas(
                    nestedBlock,
                    nestedPath,
                    ownerContent,
                    targetCulture,
                    visitedGuids,
                    result,
                    translationItems,
                    includeLinkedContents,
                    includeChildPages,
                    useAiTranslation,
                    tone,
                    projectId);
            }
        }
    }

    private void TraverseLinkedContentArea(
        ContentArea contentArea,
        string propertyPath,
        IContent ownerContent,
        CultureInfo targetCulture,
        HashSet<Guid> visitedGuids,
        LanguageVersionCreationResult result,
        List<TranslationWorkItem> translationItems,
        bool includeLinkedContents,
        bool includeChildPages,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (contentArea.Items == null)
            return;

        _logger.LogInformation(
            "Traversing content area on {ContentLink}, property {PropertyName}, item count {ItemCount}, target language {Language}",
            ownerContent.ContentLink,
            propertyPath,
            contentArea.Items.Count,
            targetCulture.Name);

        for (var itemIndex = 0; itemIndex < contentArea.Items.Count; itemIndex++)
        {
            var item = contentArea.Items[itemIndex];
            if (ContentReference.IsNullOrEmpty(item.ContentLink))
                continue;

            if (item.ContentGuid != Guid.Empty && visitedGuids.Contains(item.ContentGuid))
                continue;

            if (string.Equals(
                    item.ContentLink.ProviderName,
                    "CatalogContent",
                    StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation(
                    "Commerce catalog content {ContentLink} was skipped during linked-content traversal for target language {Language}",
                    item.ContentLink,
                    targetCulture.Name);
                continue;
            }

            IContent? childContent = null;
            try
            {
                var masterLanguage = GetMasterCulture(ownerContent).Name;
                childContent = GetMasterContentForCloning(item.ContentLink, masterLanguage);
                _logger.LogInformation(
                    "Loaded content area child {ChildContentLink} as master language {MasterLanguage} for target language {TargetLanguage}",
                    item.ContentLink,
                    masterLanguage,
                    targetCulture.Name);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load child content {ContentLink} for language version creation", item.ContentLink);
            }

            if (childContent == null)
            {
                _logger.LogInformation("Content area child {ChildContentLink} could not be loaded", item.ContentLink);
                continue;
            }

            if (!includeLinkedContents)
                continue;

            ProcessNode(
                childContent,
                targetCulture,
                visitedGuids,
                result,
                translationItems,
                includeLinkedContents,
                includeChildPages,
                useAiTranslation,
                tone,
                projectId);
        }
    }

    private void TraverseChildPages(
        IContent content,
        CultureInfo targetCulture,
        HashSet<Guid> visitedGuids,
        LanguageVersionCreationResult result,
        List<TranslationWorkItem> translationItems,
        bool includeLinkedContents,
        bool includeChildPages,
        bool useAiTranslation,
        TranslationTone tone,
        int? projectId)
    {
        if (content is not PageData)
            return;

        foreach (var childPage in _contentRepository.GetChildren<PageData>(content.ContentLink))
        {
            try
            {
                var masterChild = GetMasterContentForCloning(childPage.ContentLink, childPage);
                ProcessNode(
                    masterChild,
                    targetCulture,
                    visitedGuids,
                    result,
                    translationItems,
                    includeLinkedContents,
                    includeChildPages,
                    useAiTranslation,
                    tone,
                    projectId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to process child page {ContentLink} for language version creation", childPage.ContentLink);
            }
        }
    }

    private Project? ResolveProject(LanguageVersionCreationRequest request, IContent rootContent)
    {
        if (request.CreateNewProject && request.ProjectId.HasValue)
            throw new InvalidOperationException("Choose an existing project or create a new project, not both.");

        if (request.CreateNewProject)
        {
            var project = new Project
            {
                Name = $"{rootContent.Name}-translations-{DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}"
            };
            _projectRepository.Save(project);
            return project;
        }

        if (!request.ProjectId.HasValue)
            return null;

        return _projectRepository.Get(request.ProjectId.Value)
            ?? throw new InvalidOperationException($"Project '{request.ProjectId.Value}' was not found.");
    }

    private void AddDraftToProject(int projectId, IContent content) =>
        ProjectItemHelper.SaveDraft(_projectRepository, projectId, content);

    private List<CultureInfo> ResolveTargetCultures(LanguageVersionCreationRequest request, CultureInfo masterCulture)
    {
        var enabledLanguages = _languageBranchRepository.ListEnabled().ToList();

        if (request.AllLanguages || request.TargetLanguages == null || request.TargetLanguages.Count == 0)
        {
            return enabledLanguages
                .Where(lb => !lb.Culture.Name.Equals(masterCulture.Name, StringComparison.OrdinalIgnoreCase))
                .Select(lb => lb.Culture)
                .ToList();
        }

        var targetLanguageSet = request.TargetLanguages.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return enabledLanguages
            .Where(lb => targetLanguageSet.Contains(lb.LanguageID) || targetLanguageSet.Contains(lb.Culture.Name))
            .Where(lb => !lb.Culture.Name.Equals(masterCulture.Name, StringComparison.OrdinalIgnoreCase))
            .Select(lb => lb.Culture)
            .ToList();
    }

    private static CultureInfo GetMasterCulture(IContent content)
    {
        if (content is ILocalizable localizable && localizable.MasterLanguage != null)
        {
            return localizable.MasterLanguage;
        }

        return new CultureInfo("en");
    }

    private bool IsSysRoot(IContent content) =>
        string.Equals(
            _contentTypeRepository.Load(content.ContentTypeID)?.Name,
            "SysRoot",
            StringComparison.OrdinalIgnoreCase);

    private static CultureInfo? GetContentCulture(IContent content)
    {
        if (content is ILocalizable localizable)
        {
            return localizable.Language;
        }

        return null;
    }

    private static bool TryGetTranslatableText(object? value, out string text)
    {
        switch (value)
        {
            case string stringValue when !string.IsNullOrWhiteSpace(stringValue):
                text = stringValue;
                return true;
            case XhtmlString xhtml when !string.IsNullOrWhiteSpace(xhtml.ToHtmlString()):
                text = xhtml.ToHtmlString();
                return true;
            default:
                text = string.Empty;
                return false;
        }
    }

    private static bool IsNotTranslatable(PropertyData property) =>
        property is PropertyDropDownList
            || property is PropertyUrl
            || property is PropertyDate
            || property is PropertyGuid
            || property is PropertyAppSettings
            || property is PropertyAppSettingsMultiple
            || property is PropertyCheckBoxList
            || property is PropertyLanguage
            || property is PropertyTimeSpan
            || property is PropertyBlob
            || property is PropertySelector;

    private static bool IsExcludedProperty(IContent content, PropertyData property) =>
        string.Equals(content.ContentLink.ProviderName, "CatalogContent", StringComparison.OrdinalIgnoreCase)
        && string.Equals(property.Name, "SeoUri", StringComparison.OrdinalIgnoreCase);

    private static bool HasSelectionFactory(IContent content, PropertyDefinition propertyDefinition) =>
        HasSelectionFactory(content.GetType(), propertyDefinition.Name);

    private static bool IsCommerceCatalogContent(IContent content)
    {
        if (string.Equals(
                content.ContentLink?.ProviderName,
                "CatalogContent",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        for (var type = content.GetType(); type != null; type = type.BaseType)
        {
            if (string.Equals(type.FullName, CommerceCatalogContentBaseTypeName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool HasSelectionFactory(Type contentType, string propertyName)
    {
        for (var type = contentType; type != null; type = type.BaseType)
        {
            if (HasSelectionAttribute(type.GetProperty(
                    propertyName,
                    System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.DeclaredOnly)))
            {
                return true;
            }
        }

        foreach (var interfaceType in contentType.GetInterfaces())
        {
            if (HasSelectionAttribute(interfaceType.GetProperty(propertyName)))
                return true;
        }

        return false;
    }

    private static bool HasSelectionAttribute(System.Reflection.PropertyInfo? property) =>
        property?.GetCustomAttributes(inherit: true)
            .Any(attribute =>
            {
                var attributeName = attribute.GetType().Name;
                return attributeName.Equals("SelectOneAttribute", StringComparison.Ordinal)
                    || attributeName.Equals("SelectManyAttribute", StringComparison.Ordinal);
            }) == true;

    private static string GetPropertyAttributeNames(Type contentType, string propertyName)
    {
        var attributes = new List<string>();
        for (var type = contentType; type != null; type = type.BaseType)
        {
            var property = type.GetProperty(
                propertyName,
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.DeclaredOnly);
            if (property != null)
            {
                attributes.AddRange(property.GetCustomAttributes(inherit: true).Select(attribute => attribute.GetType().FullName ?? attribute.GetType().Name));
            }
        }

        foreach (var interfaceType in contentType.GetInterfaces())
        {
            var property = interfaceType.GetProperty(propertyName);
            if (property != null)
            {
                attributes.AddRange(property.GetCustomAttributes(inherit: true).Select(attribute => attribute.GetType().FullName ?? attribute.GetType().Name));
            }
        }

        return attributes.Count == 0 ? "<none>" : string.Join(", ", attributes.Distinct(StringComparer.Ordinal));
    }

    private static bool IsUrl(string text)
    {
        if (Uri.TryCreate(text.Trim(), UriKind.Absolute, out var absoluteUri)
            && (absoluteUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || absoluteUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var trimmed = text.TrimStart();
        return trimmed.StartsWith("/", StringComparison.Ordinal)
            || trimmed.StartsWith("~/", StringComparison.Ordinal)
            || trimmed.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
    }
}
