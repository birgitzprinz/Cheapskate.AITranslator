# Cheapskate.AITranslator

<img src="assets/skate-icon.svg" alt="Cheapskate AI Translator skate icon" width="128" />

Optimizely CMS 13 add-on for creating draft language versions and optionally translating language-specific content with Google Gemini, GroqCloud, Azure Translator, DeepL, or a custom OpenAI-compatible provider.

## Repository scope

This README is the developer and maintainer documentation for the repository. The NuGet package ships a shorter user-facing guide from [nuget/README.md](nuget/README.md).

## Release notes

### 2.1.0

- Brings the CMS 12 line's provider configuration, CMS project drafts, recursive translation, persistent Hangfire processing, job progress and administrator controls, API-key encryption, and provider/prompt improvements to the CMS 13 line.
- Retains CMS 13 `ExperienceData` translation support, including nested `UnstructuredData`, inline blocks, and optionally linked shared content.

### 2.0.1

- Added support for translating `ExperienceData`, including nested `UnstructuredData`, inline blocks, and optionally linked shared content.
- This project uses AI-assisted development alongside human review, testing, and maintenance.

## Requirements and compatibility

- .NET 10.
- Optimizely CMS 13.x only. The package dependency range is `>= 13.0.0` and `< 14.0.0`.
- A CMS application with Shell UI and edit UI packages enabled.
- At least one configured site language for target language branches.
- An API key for the selected provider when AI translation is enabled.

The `main` branch and 2.x package line target CMS 13 and .NET 10. The `CMS-12-base` branch is the legacy CMS 12 line and remains on the 1.x package line with .NET 8.

## Features

- Creates draft language branches without publishing content.
- Supports all missing languages or one selected target language.
- Optionally follows linked content in `ContentArea` properties and creates/translates those branches.
- Optionally processes all descendant pages recursively.
- Adds generated drafts to an existing CMS project or creates a new project for the batch.
- Avoids duplicate processing and protects recursive content graphs with visited-content tracking.
- Copies language-specific properties and preserves inherited properties.
- Supports Google Gemini, GroqCloud, Azure Translator, DeepL API Free, and custom OpenAI-compatible endpoints.
- Runs AI translation as persistent Hangfire jobs after draft creation and reports live item progress.
- Uses configurable input/output token limits for chat-completion providers; native Azure and DeepL requests use their provider-specific limits.
- Provides localized Dojo editor UI and an icon-only toolbar command.

## Architecture

```mermaid
flowchart TD
    Editor[Optimizely Edit UI] --> Command[Dojo Create Language Versions command]
    Command --> Dialog[Language version dialog]
    Dialog --> Options[GET language-version-creator/options]
    Dialog --> Create[POST language-version-creator/create]
    Create --> Controller[LanguageVersionCreatorController]
    Controller --> Creation[LanguageVersionCreationService]
    Creation --> Repository[Optimizely IContentRepository]
    Creation --> Queue[Translation job queue]
    Queue --> Hangfire[Hangfire SQL Server storage]
    Hangfire --> Worker[Background translation processor]
    Queue --> Store[Optimizely Dynamic Data Store job payloads and checkpoints]
    Worker --> Provider[TranslationProviderClients]
    Provider --> Gemini[Gemini/Groq/custom OpenAI-compatible API]
    Provider --> Azure[Azure Translator API]
    Provider --> DeepL[DeepL API]
    Worker --> Repository
    Settings[Settings MVC page] --> SettingsController[AiTranslationSettingsController]
    SettingsController --> Store[Optimizely Dynamic Data Store]
    Creation --> Store
```

### Main components

- `Controllers/LanguageVersionCreatorController.cs`: authenticated API endpoints for localizability, options, creation, and translation status.
- `Services/LanguageVersionCreationService.cs`: resolves target cultures, creates draft branches, copies properties, optionally traverses linked content, and queues translation work.
- `Services/AiTranslationJobQueue.cs`: persists work and enqueues Hangfire jobs using only an opaque job ID.
- `Services/AiTranslationJobProcessor.cs`: resumes from durable translation checkpoints, batches unfinished work, and saves each content-language branch once.
- `Services/AiTranslationJobStore.cs`: persists job payloads, translated results, and progress in Optimizely Dynamic Data Store.
- `Services/TranslationProviderClients.cs`: provider-specific HTTP clients and the shared OpenAI-compatible chat-completions implementation.
- `Controllers/AiTranslationSettingsController.cs`: administrator settings page and provider-default handling.
- `ClientResources/commands/CreateLanguageVersionsCommand.js`: editor command and i18n-backed tooltip.
- `ClientResources/widgets/LanguageVersionCreatorDialog.js`: language selection, recursive content options, project targeting, AI option, tone selection, and job progress.
- `Create-ModuleZip.ps1`: stages `module.config` and client resources into the versioned protected module ZIP.

## Function call chains

### Create language versions

```text
CreateLanguageVersionsCommand._execute()
  -> LanguageVersionCreatorDialog.show()
  -> GET /api/cheapskate/ai-translator/language-version-creator/options
  -> LanguageVersionCreatorController.GetOptions()
  -> LanguageVersionCreationService.GetLanguageOptions()

LanguageVersionCreatorDialog._onSubmit()
  -> POST /api/cheapskate/ai-translator/language-version-creator/create
  -> LanguageVersionCreatorController.Create()
  -> LanguageVersionCreationService.CreateLanguageVersionsAsync()
  -> ResolveTargetCultures()
  -> ProcessNode(root)
  -> CopyLanguageSpecificProperties()
  -> TraverseContentAreas() when IncludeLinkedContents is true
  -> TraverseChildPages() when IncludeChildPages is true
  -> ProjectItemHelper.SaveDraft() when a project is selected
  -> IContentRepository.Save()
```

### Background AI translation

```text
CreateLanguageVersionsAsync()
  -> AiTranslationJobQueue.Enqueue()
  -> Hangfire SQL Server job
  -> AiTranslationJobProcessor
  -> TranslationProviderClients.TranslateAsync()
  -> Gemini/Groq/custom chat-completions or Azure/DeepL native API
  -> parse translation response
  -> writable content clone
  -> IContentRepository.Save()
  -> dialog polls translation-status/{jobId} and updates the progress bar
```

### Persistent jobs and dashboard

The add-on initializer automatically registers Hangfire SQL Server storage and starts a Hangfire server using the host's `ConnectionStrings:EPiServerDB` connection string. The database account must be allowed to create the Hangfire schema and tables. Each Hangfire job carries a job ID plus page and language metadata; the full translation work payload, translated results, and per-item checkpoints are stored in the CMS Dynamic Data Store. The processor translates unfinished batches, checkpoints completed results, and applies translations to draft content. Retries reuse saved results. Hangfire makes up to 10 automatic retries for transient errors; HTTP 429 and explicit provider quota responses (including DeepL HTTP 456) fail without automatic retries.

To expose the administrator dashboard, add the middleware after authentication and authorization and before endpoint mapping:

```csharp
app.UseAuthentication();
app.UseAuthorization();
app.UseCheapskateAiTranslatorDashboard();
```

The dashboard is available at `/episerver/backoffice/ai-translator-jobs` by default and is limited to authenticated users in `CmsAdmins` or `Administrators`. Failed jobs can be requeued; other dashboard mutations remain blocked. Pass a different path to avoid conflicts with an existing dashboard:

```csharp
app.UseCheapskateAiTranslatorDashboard("/backoffice/ai-translator-jobs");
```

If the CMS already registers a Hangfire dashboard using the same `EPiServerDB` storage, add-on jobs are visible there; keep that dashboard middleware and do not register this extension unless you want an additional dashboard. Avoid registering both dashboards at the same path, since middleware order determines which one handles requests.

### Settings persistence

```text
AiTranslationSettingsController.Index POST
  -> preserve masked API keys per provider
  -> AiTranslationSettingsService.Save()
  -> encrypt provider API keys with AES-256-GCM
  -> save encrypted provider configuration and selected provider
```

### Provider API-key encryption

Provider API keys are encrypted with AES-256-GCM before being serialized into the CMS Dynamic Data Store. The add-on requires `CheapskateAiTranslator:EncryptionKey`, a Base64-encoded 32-byte key. Generate a key with:

```powershell
[Convert]::ToBase64String([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

Supply it through runtime configuration, such as the `CheapskateAiTranslator__EncryptionKey` environment variable, a CI/CD secret transformation, or Azure Key Vault. Do not commit the actual encryption key to source control. Keep the same key available to every application instance and retain a secure backup; changing or losing it prevents decryption and requires provider credentials to be entered again.

On the first use of version 2.1.0, previous provider configuration stores containing plaintext API keys are removed and AI translation is disabled until configured again. Re-enter each provider's information and API key in **Settings > AI Translator**.

## Installation and user guide

Install the package into the Optimizely CMS 13 web project:

```powershell
dotnet add .\YourCmsProject.csproj package Cheapskate.AITranslator --version 2.1.0
dotnet restore .\YourCmsProject.csproj
dotnet build .\YourCmsProject.csproj
```

Restart the CMS application after installation. The package registers the protected client module and adds **AI Translator** under the CMS Settings menu.

1. Sign in as a CMS administrator and open **Settings > AI Translator**.
2. Add one or more provider configurations (one per provider), select the provider to use, enable **AI translation**, and save.
3. Open localizable content in the editor and select the skate icon command **Create Language Versions**.
4. Choose all missing languages or one specific language.
5. Optionally add the generated drafts to an existing CMS project or create a project for this batch.
6. Check **Include linked contents** to create and translate content referenced from `ContentArea` properties.
7. Check **Translate linked catalog contents** to opt in to Commerce catalog content; it is skipped, including draft creation, by default.
8. Check **Include child pages recursively** to process all descendant pages.
9. Check **Use AI translation after creating drafts** when AI translation is configured.
10. Optionally choose a translation tone and create the drafts.

Language creation always creates draft versions and never publishes content. Linked content and child pages are processed once per language when selected. Commerce content inheriting from `CatalogContentBase` is excluded unless **Translate linked catalog contents** is checked. Drafts are linked to the selected project, and translated properties remain in that project. AI translation runs in persistent Hangfire jobs after draft creation; the dialog polls the job status and updates a progress bar as translation work finishes.

The NuGet package contains the shorter end-user guide from [nuget/README.md](nuget/README.md).

## Provider configuration reference

- **Google Gemini**: uses the Google OpenAI-compatible chat-completions endpoint. The model field is editable and defaults to `gemini-3.5-flash-lite`.
- **GroqCloud**: uses the OpenAI-compatible chat-completions endpoint. The model field is editable and defaults to `openai/gpt-oss-20b`.
- **Microsoft Azure Translator**: uses the native Azure Translator API and requires the Azure region.
- **DeepL API Free**: uses the native DeepL translation API.
- **Other**: configures a custom OpenAI-compatible endpoint, model, and token limits.

Each provider can have one editable configuration. Select one configured provider for new translation jobs. The model field and token limits are available for Gemini, GroqCloud, and custom chat-completion providers only. **Conserve API calls** groups requests within provider limits: chat-completion providers use the configured token limits, Azure Translator uses its native request limits, and DeepL requests are split to keep the encoded body within 128 KiB. Provider API keys are encrypted in the CMS settings store and are not written to source control.

Providers are registered through `IAiTranslationProvider` with stable string identifiers and concrete settings types. Settings from earlier releases are migrated from their enum-based Dynamic Data Store records on first load; the legacy types remain only as migration readers.

## Development

Restore with the included Optimizely feed configuration:

```powershell
dotnet restore .\src\Cheapskate.AITranslator\Cheapskate.AITranslator.csproj --configfile .\nuget.config
```

Run tests:

```powershell
dotnet test .\Cheapskate.AITranslator.sln --no-restore
```

Build the protected module ZIP:

```powershell
dotnet msbuild .\src\Cheapskate.AITranslator\Cheapskate.AITranslator.csproj /t:CheapskateCreateAddonZip /p:Configuration=Release
```

Create the NuGet package:

```powershell
dotnet pack .\src\Cheapskate.AITranslator\Cheapskate.AITranslator.csproj -c Release --configfile .\nuget.config --output .\artifacts
```

The package is built from the custom nuspec and includes the release DLL, versioned module ZIP, package README, icon, and MSBuild target that copies the module into a consuming CMS application.

## Build and compiler settings

Release builds explicitly enable:

- `Deterministic=true`
- `ContinuousIntegrationBuild=true`
- `Optimize=true`
- `DebugType=portable`
- `DebugSymbols=true`

These settings make the packaged assembly reproducible and optimized while retaining portable debugging symbols in the build output.

This project uses AI-assisted development alongside human review, testing, and maintenance.

## Testing notes

The tests use fake HTTP responses and do not call external providers. Optional local API-key environment variables are `CHEAPSKATE_GEMINI_API_KEY`, `CHEAPSKATE_AZURE_TRANSLATOR_API_KEY`, and `CHEAPSKATE_GROQ_API_KEY`. No key is stored in the repository.

## License

Copyright (c) 2026 Linh Doan

This project is open source under the [MIT License](LICENSE).
