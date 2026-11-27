using Hangfire.Client;
using Hangfire.Common;

namespace Cheapskate.AITranslator.Services;

public sealed class AiTranslationJobMetadataFilter : JobFilterAttribute, IClientFilter
{
    public void OnCreating(CreatingContext context)
    {
        if (context.Job.Type != typeof(AiTranslationJobProcessor)
            || context.Job.Method.Name != nameof(AiTranslationJobProcessor.ExecuteAsync)
            || context.Job.Args.Count < 4)
        {
            return;
        }

        context.SetJobParameter("PageId", context.Job.Args[1]);
        context.SetJobParameter("SourceLanguage", context.Job.Args[2]);
        context.SetJobParameter("TargetLanguage", context.Job.Args[3]);
    }

    public void OnCreated(CreatedContext context) { }
}
