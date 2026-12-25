using System.Reflection;
using Cheapskate.AITranslator.Services;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class WritableCloneMethodResolverTests
{
    [Fact]
    public void Resolve_PrefersMethodDeclaredByMostDerivedContentType()
    {
        var resolverType = typeof(LanguageVersionCreationService).Assembly.GetType(
            "Cheapskate.AITranslator.Services.WritableCloneMethodResolver",
            throwOnError: true)!;
        var resolve = resolverType.GetMethod(
            "Resolve",
            BindingFlags.Public | BindingFlags.Static)!;

        var method = (MethodInfo?)resolve.Invoke(
            null,
            [typeof(DerivedContent), typeof(object)]);

        Assert.NotNull(method);
        Assert.Equal(typeof(DerivedContent), method!.DeclaringType);
        Assert.Equal(typeof(DerivedContent), method.ReturnType);
    }

    [Fact]
    public void Resolve_FindsBaseCloneMethodWhenProxyHidesItWithIncompatibleReturnType()
    {
        var method = Resolve(typeof(ProxyLikeContent), typeof(string));

        Assert.NotNull(method);
        Assert.Equal(typeof(BaseCloneContent), method!.DeclaringType);
        Assert.Equal("base clone", method.Invoke(new ProxyLikeContent(), null));
    }

    [Fact]
    public void Resolve_FindsExplicitCloneMethodThroughImplementedInterface()
    {
        var method = Resolve(typeof(InterfaceProxyContent), typeof(string));

        Assert.NotNull(method);
        Assert.Equal(typeof(ICloneProvider), method!.DeclaringType);
        Assert.Equal("interface clone", method.Invoke(new InterfaceProxyContent(), null));
    }

    private static MethodInfo? Resolve(Type contentType, Type compatibleReturnType)
    {
        var resolverType = typeof(LanguageVersionCreationService).Assembly.GetType(
            "Cheapskate.AITranslator.Services.WritableCloneMethodResolver",
            throwOnError: true)!;
        var resolve = resolverType.GetMethod(
            "Resolve",
            BindingFlags.Public | BindingFlags.Static)!;

        return (MethodInfo?)resolve.Invoke(null, [contentType, compatibleReturnType]);
    }

    private class BaseContent
    {
        public object CreateWritableClone() => new BaseContent();
    }

    private sealed class DerivedContent : BaseContent
    {
        public new DerivedContent CreateWritableClone() => new();
    }

    private class BaseCloneContent
    {
        public string CreateWritableClone() => "base clone";
    }

    private sealed class ProxyLikeContent : BaseCloneContent
    {
        public new object CreateWritableClone() => new();
    }

    private interface ICloneProvider
    {
        string CreateWritableClone();
    }

    private sealed class InterfaceProxyContent : ICloneProvider
    {
        string ICloneProvider.CreateWritableClone() => "interface clone";
    }
}
