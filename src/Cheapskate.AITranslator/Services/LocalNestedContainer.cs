using EPiServer.Core;

namespace Cheapskate.AITranslator.Services;

internal static class LocalNestedContainer
{
    public static bool IsContainer(object? value)
    {
        if (value is BlockData)
            return true;

        if (ListValueAccessor.TryCreate(value, out _))
            return true;

        if (value is IContent content)
            return content.ContentLink.ID == 0;

        if (value == null)
            return false;

        var type = value.GetType();
        return !type.IsPrimitive
            && !type.IsEnum
            && !type.IsValueType
            && type != typeof(string)
            && type.Namespace?.StartsWith("System", StringComparison.Ordinal) != true
            && type.Namespace?.StartsWith("EPiServer", StringComparison.Ordinal) != true;
    }
}
