using System.Text.Json;
using EPiServer.Data;
using EPiServer.Data.Dynamic;
using EPiServer.Core;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationJobStore
{
    private const string StoreName = "CheapskateAiTranslationJobs";
    private static readonly object StoreLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Create(string jobId, IReadOnlyCollection<TranslationWorkItem> items)
    {
        var payload = new AiTranslationJobPayload
        {
            Items = items.Select(item => new AiTranslationJobItem
            {
                ContentLink = item.ContentLink.ToString(),
                Language = item.Language,
                PropertyName = item.PropertyName,
                SourceText = item.SourceText,
                Tone = item.Tone,
                ProjectId = item.ProjectId
            }).ToList()
        };
        var record = new AiTranslationJobRecord
        {
            State = TranslationJobState.Queued,
            Total = payload.Items.Count,
            PayloadJson = JsonSerializer.Serialize(payload, JsonOptions),
            UpdatedUtc = DateTime.UtcNow
        };

        GetStore().Save(record, GetIdentity(jobId));
    }

    public TranslationJobStatus? GetStatus(string jobId)
    {
        if (!TryGetIdentity(jobId, out var identity))
            return null;

        var record = GetStore().Load<AiTranslationJobRecord>(identity);
        return record == null
            ? null
            : new TranslationJobStatus
            {
                JobId = jobId,
                State = record.State,
                Total = record.Total,
                Translated = record.State == TranslationJobState.Completed ? record.Total : record.Translated,
                Completed = record.State == TranslationJobState.Completed ? record.Total : record.Completed,
                Error = record.Error
            };
    }

    public AiTranslationJobRecord Load(string jobId)
    {
        var record = GetStore().Load<AiTranslationJobRecord>(GetIdentity(jobId));
        return record ?? throw new InvalidOperationException($"Translation job '{jobId}' was not found.");
    }

    public AiTranslationJobPayload LoadPayload(AiTranslationJobRecord record)
    {
        return JsonSerializer.Deserialize<AiTranslationJobPayload>(record.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException("The persisted AI translation job payload is invalid.");
    }

    public void SavePayload(string jobId, AiTranslationJobRecord record, AiTranslationJobPayload payload)
    {
        record.PayloadJson = JsonSerializer.Serialize(payload, JsonOptions);
        record.Translated = payload.Items.Count(item => item.TranslationCompleted);
        record.Completed = payload.Items.Count(item => item.Applied);
        record.UpdatedUtc = DateTime.UtcNow;
        GetStore().Save(record, GetIdentity(jobId));
    }

    public void Update(string jobId, Action<AiTranslationJobRecord> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        var store = GetStore();
        var identity = GetIdentity(jobId);
        var record = store.Load<AiTranslationJobRecord>(identity)
            ?? throw new InvalidOperationException($"Translation job '{jobId}' was not found.");
        update(record);
        record.UpdatedUtc = DateTime.UtcNow;
        store.Save(record, identity);
    }

    public void MarkFailed(string jobId, string error)
    {
        Update(jobId, record =>
        {
            record.State = TranslationJobState.Failed;
            record.Error = error;
        });
    }

    public void ClearPayload(string jobId)
    {
        Update(jobId, record => record.PayloadJson = string.Empty);
    }

    private static DynamicDataStore GetStore()
    {
        var factory = DynamicDataStoreFactory.Instance;
        var store = factory.GetStore(StoreName);
        if (store != null)
            return store;

        lock (StoreLock)
        {
            return factory.GetStore(StoreName)
                ?? factory.CreateStore(StoreName, typeof(AiTranslationJobRecord));
        }
    }

    private static Identity GetIdentity(string jobId)
    {
        if (!TryGetIdentity(jobId, out var identity))
            throw new ArgumentException("The translation job ID is invalid.", nameof(jobId));

        return identity;
    }

    private static bool TryGetIdentity(string jobId, out Identity identity)
    {
        if (Guid.TryParseExact(jobId, "N", out var guid))
        {
            identity = Identity.NewIdentity(guid);
            return true;
        }

        identity = null!;
        return false;
    }
}

public sealed class AiTranslationJobRecord
{
    public TranslationJobState State { get; set; }
    public int Total { get; set; }
    public int Translated { get; set; }
    public int Completed { get; set; }
    public string? Error { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime UpdatedUtc { get; set; }
}

public sealed class AiTranslationJobPayload
{
    public List<AiTranslationJobItem> Items { get; set; } = [];
}

public sealed class AiTranslationJobItem
{
    public string ContentLink { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string SourceText { get; set; } = string.Empty;
    public TranslationTone Tone { get; set; }
    public int? ProjectId { get; set; }
    public string? Translation { get; set; }
    public bool TranslationCompleted { get; set; }
    public bool Applied { get; set; }

    public TranslationWorkItem ToWorkItem(string jobId)
    {
        if (!ContentReference.TryParse(ContentLink, out var contentLink))
            throw new InvalidOperationException($"Persisted content reference '{ContentLink}' is invalid.");

        return new TranslationWorkItem(jobId, contentLink, Language, PropertyName, SourceText, Tone, ProjectId);
    }
}
