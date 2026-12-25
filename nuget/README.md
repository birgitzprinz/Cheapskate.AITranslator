# Cheapskate.AITranslator

Optimizely CMS 12 add-on for creating draft language versions and optionally translating language-specific text properties through Google Gemini, GroqCloud, Azure Translator, DeepL, or a custom OpenAI-compatible provider.

The first published package release is **1.1.0**. Versions 1.0.11 through 1.0.20 were development versions and were not published to the Optimizely NuGet feed; their changes are consolidated in this release.

## Requirements

- .NET 8.
- Optimizely CMS 12.x.
- A CMS application with Shell UI and edit UI packages enabled.
- The CMS TinyMCE package for the rich-text assistant control.
- At least one configured site language for target language branches.
- An API key for the selected provider when AI translation is enabled.

This package is compatible with CMS versions `>= 12.0.0` and `< 13.0.0`. CMS 13 is not supported by this package.

## Installation

Install the package into the Optimizely CMS web project:

```powershell
dotnet add .\YourCmsProject.csproj package Cheapskate.AITranslator --version 1.2.1
dotnet restore .\YourCmsProject.csproj
dotnet build .\YourCmsProject.csproj
```

Restart the CMS application after installation. The package registers the protected client module and adds **AI Translator** under the CMS Settings menu.

### Provider API-key encryption and upgrade

Provider API keys are encrypted with AES-256-GCM before being stored in the CMS Dynamic Data Store. Configure `CheapskateAiTranslator:EncryptionKey` as a Base64-encoded 32-byte key. For example, the application configuration can contain:

```json
{
  "CheapskateAiTranslator": {
    "EncryptionKey": "<base64-encoded 32-byte key>"
  }
}
```

Do not commit the actual key to source control. Supply it with a CI/CD secret transformation or through runtime configuration such as the `CheapskateAiTranslator__EncryptionKey` environment variable or Azure Key Vault. Keep the key stable, available on every application instance, and backed up securely. If it is changed or lost, saved provider API keys cannot be decrypted.

**Upgrade note:** The first time version 1.1.0 initializes encrypted storage, it removes provider configuration stores from earlier versions because those stores contain plaintext credentials. Re-enter each provider's information and API key in **Settings > AI Translator** after upgrading.

Persistent translation jobs require the host's `ConnectionStrings:EPiServerDB` SQL Server connection string. The database account must be able to create Hangfire's schema and tables during application startup. For example, configure the existing CMS database connection:

```json
{
  "ConnectionStrings": {
    "EPiServerDB": "<your CMS SQL Server connection string>"
  }
}
```

For the administrator Hangfire dashboard, add the middleware after authentication/authorization and before endpoint mapping:

```csharp
using Cheapskate.AITranslator.Infrastructure.Episerver;

app.UseAuthentication();
app.UseAuthorization();
app.UseCheapskateAiTranslatorDashboard();
```

The dashboard is available at `/episerver/backoffice/ai-translator-jobs` by default. Authenticated `CmsAdmins` and `Administrators` can requeue failed jobs; other dashboard mutations are blocked. Pass a different path to avoid conflicts with an existing dashboard:

```csharp
app.UseCheapskateAiTranslatorDashboard("/backoffice/ai-translator-jobs");
```

If the CMS already registers a Hangfire dashboard using the same `EPiServerDB` storage, add-on jobs are visible there; keep that dashboard middleware and omit this extension unless you want an additional dashboard. Avoid registering two dashboards at the same path because middleware order determines which handles the request.

HTTP 429 and provider responses that explicitly indicate exhausted quota are surfaced as failed jobs without Hangfire's automatic retries. Other failures retain the configured 10 retries.

## Configuration

1. Sign in as a CMS administrator.
2. Open **Settings > AI Translator**.
3. Add a configuration for each provider you want to use, then choose one configured provider.
4. Enable **AI translation** and save the settings.
5. To enable interactive writing assistance, select a configured chat-completion provider and check **Enable Writing Assistant**. This option is unavailable for Azure Translator and DeepL and does not require **AI translation** to be enabled.

Available providers:

- **Google Gemini**: OpenAI-compatible endpoint; model defaults to `gemini-3.5-flash-lite`.
- **GroqCloud**: OpenAI-compatible endpoint; model defaults to `openai/gpt-oss-20b`.
- **Microsoft Azure Translator**: native Azure Translator API and region.
- **DeepL API Free**: native DeepL API.
- **Other**: custom OpenAI-compatible endpoint, model, and token limits.

The model field and input/output token limits are available for Gemini, GroqCloud, and custom chat-completion providers only. The provider Setup guide displays the relevant model guidance. **Conserve API calls** uses the configured token limits for chat-completion providers; Azure Translator uses native request limits, and DeepL requests are split to keep the encoded body within 128 KiB.

Provider API keys are encrypted in the CMS settings store and are not written to source control.

## Writing Assistant

The optional Writing Assistant helps edit text directly in CMS fields. It is
available for single-line strings, `UIHint.Textarea` fields, and `XhtmlString`
fields using the CMS TinyMCE editor. The feature requires a configured
chat-completion provider: Gemini, GroqCloud, or a custom OpenAI-compatible
provider. Azure Translator and DeepL do not support this feature.

Writing Assistant is enabled separately from **AI translation**. It uses
interactive requests rather than Hangfire jobs. The assistant sends the
selected field's current value to the configured provider and displays the
response for review; it does not save or publish CMS content by itself.

Actions:

- **Ask**: enter a custom instruction for the current field.
- **Translate**: translate into the language of the content branch being edited.
- **Summarize**, **Elaborate**, **Shorten**, **Refine**, and **Check spelling & grammar**: transform the current field text.
- **Change tone**: choose a tone and rewrite the field while preserving its meaning.

For rich text, image markup, link destinations, and source attributes are
protected during generation where possible. The preview sanitizes the result
and restores source attributes when the structure matches, but does not reject
responses when protected markup is changed or omitted. Review the preview
before applying it. Unsafe markup is removed; supported links include `http`,
`https`, `mailto`, and `tel`.

See the [Writing Assistant technical guide](https://github.com/birgitzprinz/Cheapskate.AITranslator/blob/CMS-12-base/docs/writing-assistant.md)
for details about the CMS editor wrappers and request flow.

## User guide

1. Open localizable non-catalog content in the CMS editor.
2. Select the skate icon command **Create Language Versions**. The command is unavailable for Commerce catalog content because Commerce manages those language versions.
3. Choose all missing languages or one specific language.
4. Optionally select an existing CMS project or create a new project for the generated drafts.
5. Check **Include linked contents** to create and translate non-catalog content referenced from ContentArea properties.
6. Check **Include child pages recursively** to process all descendant pages.
7. Check **Use AI translation after creating drafts** when AI translation is configured.
8. Optionally choose a translation tone and create the drafts.

Language creation always creates draft versions and never publishes content. Selected linked content and child pages are processed once per language. Commerce content inheriting from `CatalogContentBase` is always skipped because Commerce manages those language versions. AI translation runs in persistent Hangfire jobs after draft creation and the dialog reports translation progress. Job payloads and completed translation batches are checkpointed in the CMS Dynamic Data Store so retries can resume without repeating completed API calls.

### Using the Writing Assistant

1. Open a supported text or rich-text field in an editable content branch.
2. Select the **Writing Assistant** control beside the field or inside the TinyMCE editing area.
3. Choose an action. **Ask** opens an instruction box; enter a prompt and select **Send**. Other actions generate a result immediately. **Change tone** first asks you to choose a tone.
4. Review the generated result. Select **Cancel** or close the dialog to leave the field unchanged; select **Use result** to apply it.
5. The editor is marked as changed through its normal value/change APIs. Use the CMS's normal save or auto-save workflow to persist the content.

For TinyMCE, the assistant control is outside the configured toolbar and does not replace toolbar settings. It is unavailable when Writing Assistant is disabled or the active provider does not support chat completion. Provider quota and rate-limit errors are shown without changing the field.

This project uses AI-assisted development alongside human review, testing, and maintenance.

## License

Copyright (c) 2026 Linh Doan

This project is open source under the [MIT License](LICENSE).
