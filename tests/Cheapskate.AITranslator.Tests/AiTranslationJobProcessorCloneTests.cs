using System.Reflection;
using Cheapskate.AITranslator.Services;
using EPiServer.Core;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiTranslationJobProcessorCloneTests
{
    [Fact]
    public void GetWritableClone_AcceptsCloneMethodDeclaredWithObjectReturnType()
    {
        var source = DispatchProxy.Create<IContentWithObjectClone, ContentWithObjectCloneProxy>();
        ((ContentWithObjectCloneProxy)(object)source).Clone = source;

        var getWritableClone = typeof(AiTranslationJobProcessor).GetMethod(
            "GetWritableClone",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var clone = (IContent)getWritableClone.Invoke(null, [source])!;

        Assert.Same(source, clone);
    }

    public interface IContentWithObjectClone : IContent
    {
        object CreateWritableClone();
    }

    public class ContentWithObjectCloneProxy : DispatchProxy
    {
        public IContent? Clone { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "CreateWritableClone"
                ? Clone
                : throw new NotSupportedException($"Unexpected member '{targetMethod?.Name}'.");
    }
}
