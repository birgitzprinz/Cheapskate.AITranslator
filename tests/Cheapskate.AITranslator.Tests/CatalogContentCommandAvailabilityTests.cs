using System.Reflection;
using System.Runtime.CompilerServices;
using Cheapskate.AITranslator.Services;
using EPiServer;
using EPiServer.Core;
using Xunit;

namespace EPiServer.Commerce.Catalog.ContentTypes
{
    public abstract class CatalogContentBase : PageData
    {
    }
}

namespace Cheapskate.AITranslator.Tests
{
    public sealed class CatalogContentCommandAvailabilityTests
    {
        [Fact]
        public void IsContentLocalizable_ReturnsFalseForCommerceCatalogContent()
        {
            var contentRepository = DispatchProxy.Create<IContentRepository, TestContentRepositoryProxy>();
            ((TestContentRepositoryProxy)(object)contentRepository).Content = new TestCatalogContent();

            var service = (LanguageVersionCreationService)RuntimeHelpers.GetUninitializedObject(
                typeof(LanguageVersionCreationService));
            typeof(LanguageVersionCreationService)
                .GetField("_contentRepository", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(service, contentRepository);

            Assert.False(service.IsContentLocalizable(new ContentReference(123)));
        }

        private sealed class TestCatalogContent : EPiServer.Commerce.Catalog.ContentTypes.CatalogContentBase
        {
        }

        public class TestContentRepositoryProxy : DispatchProxy
        {
            public IContent? Content { get; set; }

            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
                targetMethod?.Name == "Get"
                    ? Content
                    : throw new NotSupportedException($"Unexpected member '{targetMethod?.Name}'.");
        }
    }
}
