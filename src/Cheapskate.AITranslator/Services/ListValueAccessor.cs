using System.Collections;
using System.Reflection;

namespace Cheapskate.AITranslator.Services;

internal sealed class ListValueAccessor
{
    private readonly object _value;
    private readonly IList? _nonGenericList;
    private readonly PropertyInfo _indexer;
    private readonly PropertyInfo _count;
    private readonly PropertyInfo? _isReadOnly;

    private ListValueAccessor(
        object value,
        Type elementType,
        IList? nonGenericList,
        PropertyInfo indexer,
        PropertyInfo count,
        PropertyInfo? isReadOnly)
    {
        _value = value;
        ElementType = elementType;
        _nonGenericList = nonGenericList;
        _indexer = indexer;
        _count = count;
        _isReadOnly = isReadOnly;
    }

    public Type ElementType { get; }

    public int Count => _nonGenericList?.Count ?? (int)_count.GetValue(_value)!;

    public bool IsReadOnly
    {
        get
        {
            if (_nonGenericList != null)
                return _nonGenericList.IsReadOnly;

            return _indexer.SetMethod == null
                || _isReadOnly?.GetValue(_value) is not bool isReadOnly
                || isReadOnly;
        }
    }

    public object? Get(int index) => _nonGenericList != null
        ? _nonGenericList[index]
        : _indexer.GetValue(_value, [index]);

    public void Set(int index, object? item)
    {
        if (IsReadOnly || _indexer.SetMethod == null)
            throw new InvalidOperationException($"List type '{_value.GetType().FullName}' is read-only.");

        if (_nonGenericList != null)
            _nonGenericList[index] = item;
        else
            _indexer.SetValue(_value, item, [index]);
    }

    public object CreateWritableCopy(Func<object?, object?> cloneItem)
    {
        var copy = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(ElementType))!;
        for (var index = 0; index < Count; index++)
            copy.Add(cloneItem(Get(index)));
        return copy;
    }

    public static bool TryCreate(object? value, out ListValueAccessor? accessor)
    {
        accessor = null;
        if (value == null)
            return false;

        var type = value.GetType();
        var listInterface = type.GetInterfaces()
            .Append(type)
            .FirstOrDefault(candidate =>
                candidate.IsGenericType
                && candidate.GetGenericTypeDefinition() == typeof(IList<>));

        if (value is IList nonGenericList)
        {
            var elementType = listInterface?.GetGenericArguments()[0] ?? typeof(object);
            var listType = typeof(IList);
            accessor = new ListValueAccessor(
                value,
                elementType,
                nonGenericList,
                listType.GetProperty("Item")!,
                listType.GetProperty("Count")!,
                listType.GetProperty("IsReadOnly"));
            return true;
        }

        if (listInterface == null)
            return false;

        var collectionInterface = typeof(ICollection<>).MakeGenericType(listInterface.GetGenericArguments()[0]);
        accessor = new ListValueAccessor(
            value,
            listInterface.GetGenericArguments()[0],
            null,
            listInterface.GetProperty("Item")!,
            collectionInterface.GetProperty("Count")!,
            collectionInterface.GetProperty("IsReadOnly"));
        return true;
    }
}
