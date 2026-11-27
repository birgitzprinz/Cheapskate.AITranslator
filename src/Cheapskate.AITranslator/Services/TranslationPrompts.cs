namespace Cheapskate.AITranslator.Services;

using Cheapskate.AITranslator.Models;

/// <summary>
/// Prompt templates used by the translation providers.
/// Keep provider prompt wording here so it can be adjusted without searching service logic.
/// </summary>
public static class TranslationPrompts
{
    public const string ChatCompletionInstruction =
        "Translate only natural-language prose in each text value into the target language. Return exactly one JSON array with one object per input and exactly two fields: copy id unchanged and put the complete translated value in translated. " +
        "Return no Markdown, analysis, reasoning, explanation, or extra text. " +
        "Preserve code and comments, programming syntax and identifiers, data keys and enums, markup and attributes, templates and placeholders, regular expressions, URLs and paths, proper nouns and official titles, brands, legal citations, serial numbers, SKUs, tracking codes, currency codes and symbols, scientific/chemical notation, SI symbols, cryptographic values, and hashes exactly. Do not localize names or brands unless an official localized form is explicitly provided. " +
        "For HTML or rich text, preserve the complete value, tags, nesting, order, attributes, entities, and non-prose tokens; translate only visible natural-language text. Never summarize, omit, truncate, or reformat content.";

    public static string BuildChatCompletionPrompt(string language, TranslationTone tone, string serializedEntries) =>
        ChatCompletionInstruction + " Target language: " + language + ". Tone: " + tone + ".\n" + serializedEntries;
}
