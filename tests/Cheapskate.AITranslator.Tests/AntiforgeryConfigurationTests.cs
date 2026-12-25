using Cheapskate.AITranslator.Infrastructure.Episerver;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AntiforgeryConfigurationTests
{
    [Fact]
    public void AddCheapskateAiTranslator_PreservesAnExistingHeaderName()
    {
        var services = new ServiceCollection();
        services.Configure<AntiforgeryOptions>(options => options.HeaderName = "X-Host-CSRF");
        services.AddCheapskateAiTranslator();

        using var provider = services.BuildServiceProvider();

        Assert.Equal("X-Host-CSRF", provider.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.HeaderName);
    }

    [Fact]
    public void HostCanOverrideTheDefaultHeaderAfterAddOnRegistration()
    {
        var services = new ServiceCollection();
        services.AddCheapskateAiTranslator();
        services.Configure<AntiforgeryOptions>(options => options.HeaderName = "X-Host-CSRF");

        using var provider = services.BuildServiceProvider();

        Assert.Equal("X-Host-CSRF", provider.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.HeaderName);
    }

    [Fact]
    public void AddCheapskateAiTranslator_ConfiguresHeaderWhenHostHasNoPreference()
    {
        var services = new ServiceCollection();
        services.AddCheapskateAiTranslator();

        using var provider = services.BuildServiceProvider();

        Assert.Equal(
            "RequestVerificationToken",
            provider.GetRequiredService<IOptions<AntiforgeryOptions>>().Value.HeaderName);
    }
}
