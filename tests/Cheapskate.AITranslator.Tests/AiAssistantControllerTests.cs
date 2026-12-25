using System.Reflection;
using System.Text.Json;
using Cheapskate.AITranslator.Controllers;
using Cheapskate.AITranslator.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Cheapskate.AITranslator.Tests;

public sealed class AiAssistantControllerTests
{
    [Fact]
    public void AssistantRequestDeserializesStringToneForNonToneActions()
    {
        const string json = """
            {
              "action": "Ask",
              "prompt": "Make this clearer.",
              "sourceText": "Original text",
              "format": "PlainText",
              "tone": "Neutral",
              "contentLink": "7"
            }
            """;

        var request = JsonSerializer.Deserialize<AiAssistantRequest>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(request);
        Assert.Equal(AiAssistantAction.Ask, request!.Action);
        Assert.Equal(TranslationTone.Neutral, request.Tone);
    }

    [Fact]
    public void AssistantEndpointsRequireAuthenticationAndPostRequiresAntiforgery()
    {
        var controllerType = typeof(AiAssistantController);
        Assert.NotNull(controllerType.GetCustomAttribute<AuthorizeAttribute>());

        var availability = controllerType.GetMethod(nameof(AiAssistantController.GetAvailability));
        Assert.NotNull(availability);
        Assert.NotNull(availability!.GetCustomAttribute<HttpGetAttribute>());

        var generate = controllerType.GetMethod(nameof(AiAssistantController.Generate));
        Assert.NotNull(generate);
        Assert.NotNull(generate!.GetCustomAttribute<HttpPostAttribute>());
        Assert.NotNull(generate.GetCustomAttribute<ValidateAntiForgeryTokenAttribute>());
        Assert.NotNull(generate.GetCustomAttribute<RequestSizeLimitAttribute>());
    }
}
