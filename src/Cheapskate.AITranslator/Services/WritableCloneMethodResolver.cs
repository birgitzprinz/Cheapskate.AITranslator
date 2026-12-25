using System.Reflection;

namespace Cheapskate.AITranslator.Services;

internal static class WritableCloneMethodResolver
{
    public static MethodInfo? Resolve(Type contentType, Type compatibleReturnType)
    {
        var methods = GetTypeHierarchy(contentType)
            .SelectMany(type => type.GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => IsCompatibleCloneMethod(method, compatibleReturnType))
            .OrderByDescending(method => GetInheritanceDepth(method.DeclaringType))
            .ThenByDescending(method => GetInheritanceDepth(method.ReturnType))
            .ToArray();

        if (methods.Length == 0)
        {
            methods = contentType.GetInterfaces()
                .SelectMany(type => type.GetMethods(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                .Where(method => IsCompatibleCloneMethod(method, compatibleReturnType))
                .OrderByDescending(method => GetInheritanceDepth(method.ReturnType))
                .ToArray();
        }

        if (methods.Length == 0)
            return null;

        if (methods.Length > 1
            && GetInheritanceDepth(methods[0].DeclaringType) == GetInheritanceDepth(methods[1].DeclaringType)
            && GetInheritanceDepth(methods[0].ReturnType) == GetInheritanceDepth(methods[1].ReturnType)
            && methods[0].ReturnType != methods[1].ReturnType)
        {
            throw new InvalidOperationException(
                $"Content type '{contentType.FullName}' has ambiguous writable clone methods.");
        }

        return methods[0];
    }

    private static IEnumerable<Type> GetTypeHierarchy(Type contentType)
    {
        for (var type = contentType; type != null; type = type.BaseType)
            yield return type;
    }

    private static bool IsCompatibleCloneMethod(MethodInfo method, Type compatibleReturnType) =>
        method.Name == "CreateWritableClone"
        && !method.ContainsGenericParameters
        && method.GetParameters().Length == 0
        && compatibleReturnType.IsAssignableFrom(method.ReturnType);

    private static int GetInheritanceDepth(Type? type)
    {
        var depth = 0;
        for (var current = type; current != null; current = current.BaseType)
            depth++;

        return depth;
    }
}
