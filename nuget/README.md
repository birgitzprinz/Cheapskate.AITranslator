# Cheapskate.AITranslator

Optimizely CMS 12 add-on for creating draft language versions and optionally translating language-specific text properties through Google Gemini, GroqCloud, Azure Translator, DeepL, or a custom OpenAI-compatible provider.

The first published package release is **1.1.0**. Versions 1.0.11 through 1.0.20 were development versions and were not published to the Optimizely NuGet feed; their changes are consolidated in this release.

## Requirements

- .NET 8.
- Optimizely CMS 12.x.
- A CMS application with Shell UI and edit UI packages enabled.
- At least one configured site language for target language branches.
- An API key for the selected provider when AI translation is enabled.

This package is compatible with CMS versions `>= 12.0.0` and `< 13.0.0`. CMS 13 is not supported by this package.

## Installation

Install the package into the Optimizely CMS web project:

```powershell
dotnet add .\YourCmsProject.csproj package Cheapskate.AITranslator --version 1.1.0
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

Available providers:

- **Google Gemini**: OpenAI-compatible endpoint; model defaults to `gemini-3.5-flash-lite`.
- **GroqCloud**: OpenAI-compatible endpoint; model defaults to `openai/gpt-oss-20b`.
- **Microsoft Azure Translator**: native Azure Translator API and region.
- **DeepL API Free**: native DeepL API.
- **Other**: custom OpenAI-compatible endpoint, model, and token limits.

The model field and input/output token limits are available for Gemini, GroqCloud, and custom chat-completion providers only. The provider Setup guide displays the relevant model guidance. **Conserve API calls** uses the configured token limits for chat-completion providers; Azure Translator uses native request limits, and DeepL requests are split to keep the encoded body within 128 KiB.

Provider API keys are encrypted in the CMS settings store and are not written to source control.

## User guide

1. Open localizable content in the CMS editor.
2. Select the skate icon command **Create Language Versions**.
3. Choose all missing languages or one specific language.
4. Optionally select an existing CMS project or create a new project for the generated drafts.
5. Check **Include linked contents** to create and translate content referenced from ContentArea properties.
6. Check **Translate linked catalog contents** to opt in to Commerce catalog content; it is skipped, including draft creation, by default.
7. Check **Include child pages recursively** to process all descendant pages.
8. Check **Use AI translation after creating drafts** when AI translation is configured.
9. Optionally choose a translation tone and create the drafts.

Language creation always creates draft versions and never publishes content. Selected linked content and child pages are processed once per language. Commerce content inheriting from `CatalogContentBase` is excluded unless **Translate linked catalog contents** is checked. AI translation runs in persistent Hangfire jobs after draft creation and the dialog reports translation progress. Job payloads and completed translation batches are checkpointed in the CMS Dynamic Data Store so retries can resume without repeating completed API calls.

This project uses AI-assisted development alongside human review, testing, and maintenance.

## License

Copyright (c) 2026 Linh Doan

This project is open source under the [MIT License](LICENSE).
