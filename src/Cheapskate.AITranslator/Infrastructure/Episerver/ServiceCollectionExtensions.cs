using Microsoft.AspNetCore.Antiforgery;
using EPiServer.Shell.Modules;
using Hangfire;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Cheapskate.AITranslator.Services;

namespace Cheapskate.AITranslator.Infrastructure.Episerver;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCheapskateAiTranslator(this IServiceCollection services)
    {
        services.Configure<ProtectedModuleOptions>(options =>
        {
            if (!options.Items.Any(item => item.Name.Equals("Cheapskate.AITranslator", StringComparison.OrdinalIgnoreCase)))
                options.Items.Add(new ModuleDetails { Name = "Cheapskate.AITranslator", Assemblies = { "Cheapskate.AITranslator" } });
        });
        services.AddScoped<ILanguageVersionCreationService, LanguageVersionCreationService>();
        services.AddSingleton<AiTranslationApiKeyProtector>();
        services.AddSingleton<IAiTranslationSettingsService, AiTranslationSettingsService>();
        services.AddSingleton<IAiAssistantService, AiAssistantService>();
        services.AddSingleton<IAiTranslationProvider, GeminiTranslationProviderClient>();
        services.AddSingleton<IAiTranslationProvider, AzureTranslationProviderClient>();
        services.AddSingleton<IAiTranslationProvider, DeepLTranslationProviderClient>();
        services.AddSingleton<IAiTranslationProvider, GroqTranslationProviderClient>();
        services.AddSingleton<IAiTranslationProvider, OtherTranslationProviderClient>();
        services.AddSingleton<IAiTranslationClient, AiTranslationClient>();
        services.AddSingleton<AiTranslationJobStore>();
        services.AddSingleton<AiTranslationJobQueue>();
        services.AddSingleton<ITranslationJobQueue>(provider => provider.GetRequiredService<AiTranslationJobQueue>());
        services.AddTransient<AiTranslationJobProcessor>();
        services.AddSingleton<AiTranslationJobMetadataFilter>();
        services.AddSingleton<AiTranslationJobTerminalFailureFilter>();
        services.AddHangfire((serviceProvider, configuration) =>
        {
            var connectionString = serviceProvider.GetRequiredService<IConfiguration>()
                .GetConnectionString("EPiServerDB");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("The EPiServerDB connection string is required for persistent AI translation jobs.");

            configuration.UseSqlServerStorage(connectionString);
            configuration.UseFilter(serviceProvider.GetRequiredService<AiTranslationJobMetadataFilter>());
            configuration.UseFilter(serviceProvider.GetRequiredService<AiTranslationJobTerminalFailureFilter>());
        });
        services.AddHangfireServer();
        services.AddHttpClient();
        services.Configure<AntiforgeryOptions>(options =>
        {
            options.HeaderName ??= "RequestVerificationToken";
        });
        return services;
    }
}