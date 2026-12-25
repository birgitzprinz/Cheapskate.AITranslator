using System.Globalization;
using EPiServer;
using EPiServer.Core;
using EPiServer.Security;
using Cheapskate.AITranslator.Models;
using Cheapskate.AITranslator.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cheapskate.AITranslator.Controllers;

[ApiController]
[Authorize]
[Route("api/cheapskate/ai-translator/assistant")]
public sealed class AiAssistantController : ControllerBase
{
    private readonly IAiAssistantService _assistant;
    private readonly IContentRepository _contentRepository;
    private readonly IAntiforgery _antiforgery;
    private readonly IOptions<AntiforgeryOptions> _antiforgeryOptions;
    private readonly ILogger<AiAssistantController> _logger;

    public AiAssistantController(
        IAiAssistantService assistant,
        IContentRepository contentRepository,
        IAntiforgery antiforgery,
        IOptions<AntiforgeryOptions> antiforgeryOptions,
        ILogger<AiAssistantController> logger)
    {
        _assistant = assistant;
        _contentRepository = contentRepository;
        _antiforgery = antiforgery;
        _antiforgeryOptions = antiforgeryOptions;
        _logger = logger;
    }

    [HttpGet("availability")]
    public ActionResult<AiAssistantAvailabilityResponse> GetAvailability([FromQuery] string? contentLink)
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new AiAssistantAvailabilityResponse(
            _assistant.IsAvailable,
            tokens.RequestToken ?? string.Empty,
            _antiforgeryOptions.Value.HeaderName,
            GetEditableContentLanguage(contentLink)));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(160_000)]
    public async Task<ActionResult<AiAssistantResponse>> Generate(
        [FromBody] AiAssistantRequest request,
        CancellationToken cancellationToken)
    {
        if (!_assistant.IsAvailable)
            return StatusCode(StatusCodes.Status403Forbidden, new { code = "assistant_unavailable" });

        if (!ContentReference.TryParse(request.ContentLink, out var contentLink))
            return BadRequest(new { code = "invalid_content" });

        IContent content;
        try
        {
            content = _contentRepository.Get<IContent>(contentLink, LanguageSelector.AutoDetect());
        }
        catch (ContentNotFoundException)
        {
            return NotFound(new { code = "content_not_found" });
        }

        if (!content.QueryDistinctAccess(AccessLevel.Edit))
        {
            return Forbid();
        }

        var language = (content as ILocalizable)?.Language.Name;
        if (string.IsNullOrWhiteSpace(language))
            return BadRequest(new { code = "language_unavailable" });

        try
        {
            var result = await _assistant.GenerateAsync(request, CultureInfo.GetCultureInfo(language).Name, cancellationToken);
            return Ok(new AiAssistantResponse(result));
        }
        catch (AiTranslationQuotaExceededException)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { code = "provider_quota" });
        }
        catch (ArgumentException)
        {
            return BadRequest(new { code = "invalid_request" });
        }
        catch (InvalidOperationException)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { code = "assistant_unavailable" });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var correlationId = HttpContext.TraceIdentifier;
            _logger.LogError(
                "AI assistant request failed. Correlation {CorrelationId}; exception type {ExceptionType}",
                correlationId,
                exception.GetType().Name);
            return StatusCode(StatusCodes.Status502BadGateway, new { code = "provider_error", correlationId });
        }
    }

    private string? GetEditableContentLanguage(string? contentLink)
    {
        if (string.IsNullOrWhiteSpace(contentLink)
            || !ContentReference.TryParse(contentLink, out var parsedContentLink))
        {
            return null;
        }

        IContent content;
        try
        {
            content = _contentRepository.Get<IContent>(parsedContentLink, LanguageSelector.AutoDetect());
        }
        catch (ContentNotFoundException)
        {
            return null;
        }

        if (!content.QueryDistinctAccess(AccessLevel.Edit)
            || content is not ILocalizable localizable
            || string.IsNullOrWhiteSpace(localizable.Language.Name))
        {
            return null;
        }

        var language = localizable.Language.Name;
        try
        {
            return CultureInfo.GetCultureInfo(language).DisplayName;
        }
        catch (CultureNotFoundException)
        {
            return language;
        }
    }
}
