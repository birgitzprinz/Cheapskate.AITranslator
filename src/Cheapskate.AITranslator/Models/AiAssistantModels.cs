using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Cheapskate.AITranslator.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiAssistantAction
{
    Ask,
    Translate,
    Summarize,
    Elaborate,
    Shorten,
    Refine,
    CheckSpellingAndGrammar,
    ChangeTone
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AiAssistantFieldFormat
{
    PlainText,
    RichText
}

/// <summary>Input for an interactive AI assistant request from a CMS editor.</summary>
public sealed record AiAssistantRequest
{
    public AiAssistantAction Action { get; init; }

    [StringLength(4000)]
    public string? Prompt { get; init; }

    [StringLength(50000)]
    public string SourceText { get; init; } = string.Empty;

    public AiAssistantFieldFormat Format { get; init; }

    public TranslationTone Tone { get; init; } = TranslationTone.Neutral;

    [Required]
    [StringLength(64)]
    public string ContentLink { get; init; } = string.Empty;
}

/// <summary>Generated assistant text returned for editor review.</summary>
public sealed record AiAssistantResponse(string Result);

/// <summary>Assistant availability and an anti-forgery token for editor requests.</summary>
public sealed record AiAssistantAvailabilityResponse(
    bool Enabled,
    string RequestToken,
    string? RequestHeaderName,
    string? Language = null);
