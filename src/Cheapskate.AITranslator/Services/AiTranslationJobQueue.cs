using Hangfire;
using Cheapskate.AITranslator.Models;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationJobQueue : ITranslationJobQueue
{
    private readonly AiTranslationJobStore _store;
    private readonly IBackgroundJobClient _backgroundJobs;

    public AiTranslationJobQueue(AiTranslationJobStore store, IBackgroundJobClient backgroundJobs)
    {
        _store = store;
        _backgroundJobs = backgroundJobs;
    }

    public string Enqueue(
        IReadOnlyCollection<TranslationWorkItem> items,
        string pageId,
        string sourceLanguage,
        string targetLanguage)
    {
        ArgumentNullException.ThrowIfNull(items);
        var jobId = Guid.NewGuid().ToString("N");
        _store.Create(jobId, items);

        try
        {
            _backgroundJobs.Enqueue<AiTranslationJobProcessor>(
                processor => processor.ExecuteAsync(
                    jobId,
                    pageId,
                    sourceLanguage,
                    targetLanguage,
                    CancellationToken.None));
        }
        catch (Exception ex)
        {
            _store.MarkFailed(jobId, ex.Message);
            throw;
        }

        return jobId;
    }

    public TranslationJobStatus? GetStatus(string jobId) => _store.GetStatus(jobId);
}
