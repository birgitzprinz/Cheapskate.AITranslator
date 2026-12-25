using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using EPiServer.Core;
using EPiServer.DataAnnotations;
using EPiServer.SpecializedProperties;
using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class ListPropertyTranslationTests
{
    [Fact]
    public void LeaveNonCultureSpecificPropertyUnchanged_PreservesSharedContentAreaValueAndModificationState()
    {
        var area = new ContentArea();
        var property = new PropertyContentArea
        {
            Name = "MainContentArea",
            Value = area,
            IsLanguageSpecific = false,
            IsModified = true
        };
        var method = typeof(LanguageVersionCreationService).GetMethod(
            "LeaveNonCultureSpecificPropertyUnchanged",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var skipped = (bool)method.Invoke(null, new object[] { property })!;

        Assert.True(skipped);
        Assert.Same(area, property.Value);
        Assert.False(property.IsModified);
    }

    [Fact]
    public void CollectNestedTranslations_QueuesNestedPocoTextWithoutCultureSpecificAttribute()
    {
        var service = (LanguageVersionCreationService)RuntimeHelpers.GetUninitializedObject(
            typeof(LanguageVersionCreationService));
        var items = new List<TranslationWorkItem>();
        var list = new List<InterviewTextItem>
        {
            new()
            {
                Question = "Question text",
                Answer = new XhtmlString("<p>Answer text</p>"),
                SharedLabel = "Translate local field",
                CultureSpecificNested = new NestedTextModel { Description = "Nested local text" },
                NonCultureSpecificNested = new NestedTextModel { Description = "Do not descend here" }
            }
        };

        GetCollector().Invoke(service, new object?[]
        {
            list,
            "QuestionsAndAnswersList",
            new ContentReference(17),
            CultureInfo.GetCultureInfo("sv"),
            items,
            TranslationTone.Neutral,
            null,
            true,
            false,
            true
        });

        Assert.Collection(
            items,
            question =>
            {
                Assert.Equal("QuestionsAndAnswersList[0].Question", question.PropertyName);
                Assert.Equal("Question text", question.SourceText);
            },
            answer =>
            {
                Assert.Equal("QuestionsAndAnswersList[0].Answer", answer.PropertyName);
                Assert.Equal("<p>Answer text</p>", answer.SourceText);
            },
            sharedLabel =>
            {
                Assert.Equal("QuestionsAndAnswersList[0].SharedLabel", sharedLabel.PropertyName);
                Assert.Equal("Translate local field", sharedLabel.SourceText);
            },
            nested =>
            {
                Assert.Equal("QuestionsAndAnswersList[0].CultureSpecificNested.Description", nested.PropertyName);
                Assert.Equal("Nested local text", nested.SourceText);
            },
            nested =>
            {
                Assert.Equal("QuestionsAndAnswersList[0].NonCultureSpecificNested.Description", nested.PropertyName);
                Assert.Equal("Do not descend here", nested.SourceText);
            });
    }

    [Fact]
    public void CollectNestedTranslations_QueuesStringItemsFromIListAndListValues()
    {
            var service = (LanguageVersionCreationService)RuntimeHelpers.GetUninitializedObject(
                typeof(LanguageVersionCreationService));
            var items = new List<TranslationWorkItem>();
            IList<string> interfaceList = new GenericOnlyList<string> { "Interface item" };
            var concreteList = new List<string> { "Concrete item" };

            Collect(service, interfaceList, "InterfaceList", items);
            Collect(service, concreteList, "ConcreteList", items);

            Assert.Collection(
                items,
                item =>
                {
                    Assert.Equal("InterfaceList[0]", item.PropertyName);
                    Assert.Equal("Interface item", item.SourceText);
                },
                item =>
                {
                    Assert.Equal("ConcreteList[0]", item.PropertyName);
                    Assert.Equal("Concrete item", item.SourceText);
                });
    }

    [Fact]
    public void CollectNestedTranslations_QueuesNonCultureSpecificLocalBlockAndPropertyValues()
    {
                var service = (LanguageVersionCreationService)RuntimeHelpers.GetUninitializedObject(
                    typeof(LanguageVersionCreationService));
                var items = new List<TranslationWorkItem>();
                var block = new LocalTextBlock();
                block.Property.Add(
                    "BlockText",
                    CreatePropertyString("BlockText", "Local block text"));
                var propertyList = new List<PropertyData>
                {
                    CreatePropertyString("ItemText", "Local property text")
                };

                Collect(service, block, "LocalBlock", items);
                Collect(service, propertyList, "PropertyList", items);

                Assert.Collection(
                    items,
                    item =>
                    {
                        Assert.Equal("LocalBlock.BlockText", item.PropertyName);
                        Assert.Equal("Local block text", item.SourceText);
                    },
                    item =>
                    {
                        Assert.Equal("PropertyList[0].Value", item.PropertyName);
                        Assert.Equal("Local property text", item.SourceText);
                    });
    }

    [Fact]
    public void CloneMasterPropertyValue_ClonesListItemsBeforeTranslation()
    {
        var source = new GenericOnlyList<InterviewTextItem>
        {
            new() { Question = "Source question" }
        };
        var cloneMethod = typeof(LanguageVersionCreationService).GetMethod(
            "CloneMasterPropertyValue",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var clone = Assert.IsType<List<InterviewTextItem>>(cloneMethod.Invoke(null, new object[] { source }));
        clone[0].Question = "Translated question";

        Assert.NotSame(source[0], clone[0]);
        Assert.Equal("Source question", source[0].Question);
    }

    [Fact]
    public void TryApplyTranslation_AppliesTranslationToNestedListItem()
    {
        var source = new List<List<string>> { new() { "Source text" } };
        var rootProperty = new NestedListPropertyData
        {
            Name = "NestedList",
            Value = source,
            IsLanguageSpecific = true
        };
        typeof(PropertyData)
            .GetField("_isPropertyData", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(rootProperty, true);

        var content = DispatchProxy.Create<IContent, TestContentProxy>();
        ((TestContentProxy)(object)content).Properties.Add("NestedList", rootProperty);
        Assert.Same(rootProperty, content.Property["NestedList"]);
        Assert.Same(source, rootProperty.Value);
        object?[] arguments = { content, "NestedList[0][0]", "Translated text", null, false };
        var applyMethod = typeof(AiTranslationJobProcessor).GetMethod(
            "TryApplyTranslation",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var applied = (bool)applyMethod.Invoke(null, arguments)!;

        Assert.True(applied);
        Assert.Equal("Translated text", source[0][0]);
        Assert.True(rootProperty.IsModified);
    }

    [Fact]
    public void TryApplyTranslation_AppliesTranslationThroughNonCultureSpecificPocoProperty()
    {
        var source = new InterviewTextItem
        {
            NonCultureSpecificNested = new NestedTextModel { Description = "Source text" }
        };
        var rootProperty = new NestedListPropertyData
        {
            Name = "Interview",
            Value = source,
            IsLanguageSpecific = true
        };
        MarkAsPropertyData(rootProperty);
        var content = DispatchProxy.Create<IContent, TestContentProxy>();
        ((TestContentProxy)(object)content).Properties.Add("Interview", rootProperty);
        object?[] arguments =
        {
            content,
            "Interview.NonCultureSpecificNested.Description",
            "Translated text",
            null,
            false
        };
        var applyMethod = typeof(AiTranslationJobProcessor).GetMethod(
            "TryApplyTranslation",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var applied = (bool)applyMethod.Invoke(null, arguments)!;

        Assert.True(applied);
        Assert.Equal("Translated text", source.NonCultureSpecificNested.Description);
        Assert.True(rootProperty.IsModified);
    }

    [Fact]
    public void TryApplyTranslation_MarksEachCmsContainerPropertyModified()
    {
        var block = new LocalTextBlock();
        var blockProperty = new NestedListPropertyData
        {
            Name = "Items",
            Value = new List<string> { "Source text" },
            IsLanguageSpecific = true
        };
        MarkAsPropertyData(blockProperty);
        block.Property.Add("Items", blockProperty);

        var rootProperty = new NestedListPropertyData
        {
            Name = "LocalBlock",
            Value = block,
            IsLanguageSpecific = true
        };
        MarkAsPropertyData(rootProperty);
        var content = DispatchProxy.Create<IContent, TestContentProxy>();
        ((TestContentProxy)(object)content).Properties.Add("LocalBlock", rootProperty);
        object?[] arguments = { content, "LocalBlock.Items[0]", "Translated text", null, false };
        var applyMethod = typeof(AiTranslationJobProcessor).GetMethod(
            "TryApplyTranslation",
            BindingFlags.Static | BindingFlags.NonPublic)!;

        var applied = (bool)applyMethod.Invoke(null, arguments)!;

        Assert.True(applied);
        Assert.Equal("Translated text", Assert.IsType<List<string>>(blockProperty.Value)[0]);
        Assert.True(rootProperty.IsModified);
        Assert.True(blockProperty.IsModified);
    }

    private static MethodInfo GetCollector() =>
        typeof(LanguageVersionCreationService).GetMethod(
            "CollectNestedTranslations",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static void Collect(
        LanguageVersionCreationService service,
        object value,
        string propertyPath,
        List<TranslationWorkItem> items) =>
        GetCollector().Invoke(service, new object?[]
        {
            value,
            propertyPath,
            new ContentReference(17),
            CultureInfo.GetCultureInfo("sv"),
            items,
            TranslationTone.Neutral,
            null,
            true,
            false,
            true
        });

    private static PropertyString CreatePropertyString(string name, string value)
    {
        var property = new PropertyString
        {
            Name = name,
            Value = value,
            IsLanguageSpecific = false
        };
        typeof(PropertyData)
            .GetField("_isPropertyData", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(property, true);
        return property;
    }

    private static void MarkAsPropertyData(PropertyData property) =>
        typeof(PropertyData)
            .GetField("_isPropertyData", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(property, true);

    private sealed class InterviewTextItem
    {
        [CultureSpecific]
        public string Question { get; set; } = string.Empty;

        [CultureSpecific]
        public XhtmlString Answer { get; set; } = new();

        public string SharedLabel { get; set; } = string.Empty;

        [CultureSpecific]
        public NestedTextModel CultureSpecificNested { get; set; } = new();

        public NestedTextModel NonCultureSpecificNested { get; set; } = new();
    }

    private sealed class NestedTextModel
    {
        public string Description { get; set; } = string.Empty;
    }

    private sealed class LocalTextBlock : BlockData
    {
    }

    private sealed class GenericOnlyList<T> : IList<T>
    {
        private readonly List<T> _items = [];

        public T this[int index]
        {
            get => _items[index];
            set => _items[index] = value;
        }

        public int Count => _items.Count;

        public bool IsReadOnly => false;

        public void Add(T item) => _items.Add(item);

        public void Clear() => _items.Clear();

        public bool Contains(T item) => _items.Contains(item);

        public void CopyTo(T[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

        public int IndexOf(T item) => _items.IndexOf(item);

        public void Insert(int index, T item) => _items.Insert(index, item);

        public bool Remove(T item) => _items.Remove(item);

        public void RemoveAt(int index) => _items.RemoveAt(index);

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            GetEnumerator();
    }

    public class TestContentProxy : DispatchProxy
    {
        public PropertyDataCollection Properties { get; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name switch
            {
                "get_Property" => Properties,
                "get_ContentLink" => new ContentReference(17),
                _ => throw new NotSupportedException($"Unexpected IContent member: {targetMethod?.Name}")
            };
    }

    private sealed class NestedListPropertyData : PropertyData
    {
        private object? _value;

        public override object? Value
        {
            get => _value;
            set => _value = value;
        }

        public override PropertyDataType Type => PropertyDataType.Json;

        public override Type PropertyValueType => typeof(object);

        protected override void SetDefaultValue()
        {
        }

        public override void ParseToSelf(string value) => _value = value;
    }
}
