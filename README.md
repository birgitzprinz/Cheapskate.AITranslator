# Cheapskate.AITranslator

<img src="assets/skate-icon.svg" alt="Cheapskate AI Translator skate icon" width="128" />

Optimizely CMS 13 add-on for creating draft language versions and optionally translating language-specific content with Google Gemini, GroqCloud, Azure Translator, DeepL, or a custom OpenAI-compatible provider.

## Repository scope

This README is the developer and maintainer documentation for the repository. The NuGet package ships a shorter user-facing guide from [nuget/README.md](nuget/README.md).

## Release notes

### 2.2.0

- Ports the optional Writing Assistant to CMS 13 with independent administrator enablement, chat-completion provider support, protected requests, and preview-before-apply for supported text, textarea, and TinyMCE editors.
- Wraps native Optimizely Dojo editor widgets while preserving validation, value/change behavior, and per-field TinyMCE toolbar configuration.
- Preserves rich-text structure, images, links, safe source attributes, and supported inline styles; rejects altered protected markup and supports `http`, `https`, `mailto`, and `tel` links.
- Leaves shared non-culture-specific `ContentArea` properties unchanged while continuing to traverse linked content.
- Excludes Commerce catalog content from language-version creation and linked-content traversal; supports writable cloning for inherited and proxy-backed content.

### 2.1.1

- Adds nested `IList<>`/`List<>`, local `BlockData`, `PropertyData`, and POCO translation with reliable collection persistence.
- Allows administrators to recover from provider API keys that cannot be decrypted by entering replacement keys.
- Documents property cloning, selection, nested traversal, and apply-time validation while retaining CMS 13 `ExperienceData` and inline-block support.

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
- Optionally follows linked non-catalog content in `ContentArea` properties and creates/translates those branches.
- Optionally processes all descendant pages recursively.
- Provides an optional Writing Assistant for supported text, textarea, and rich-text editors; generated content is reviewed before applying and does not save or publish content.
- Always skips Commerce catalog content because Commerce manages its language versions.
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
- `Controllers/AiAssistantController.cs` and `Services/AiAssistantService.cs`: protected interactive editor requests and chat-completion generation.
- `ClientResources/AiAssistantEditorMixin.js` and `AiAssistantTinyMceEditor.js`: native CMS editor wrappers that preserve field behavior and TinyMCE toolbar configuration.
- `ClientResources/commands/CreateLanguageVersionsCommand.js`: editor command and i18n-backed tooltip.
- `ClientResources/widgets/LanguageVersionCreatorDialog.js`: language selection, recursive content options, project targeting, AI option, tone selection, and job progress.
- `Create-ModuleZip.ps1`: stages `module.config` and client resources into the versioned protected module ZIP.

## Writing Assistant: Dojo integration

The Writing Assistant decorates the CMS editor widgets selected by Optimizely
metadata. It does not replace the content model or save content itself.

| CMS field/editor | Descriptor | Wrapped client widget |
| --- | --- | --- |
| `string` with the default single-line editor | `AiAssistantStringEditorDescriptor` overrides the default string descriptor | Dijit's `ValidationTextBox` |
| `string` with `UIHint.Textarea` | `AiAssistantTextareaEditorDescriptor` extends the CMS textarea descriptor | Optimizely's `epi/shell/widget/ValidationTextarea` |
| `XhtmlString` | `AiAssistantXhtmlStringEditorDescriptor` extends the base descriptor | Optimizely's `epi-addon-tinymce/Editor` |

`LanguageVersionCreatorInitializer` loads and starts `AiAssistantInitializer`
when the protected client module starts. The text and textarea wrappers combine
their native widget with Optimizely's `_ContentContextMixin` and the shared
`AiAssistantEditorMixin`; the mixin adds the assistant button and adapts the
native value, validation, focus, and change APIs. The TinyMCE wrapper derives
from the CMS editor widget, waits for TinyMCE initialization, and places its
control inside `.tox-edit-area`. It does not register a toolbar plugin or
modify toolbar configuration, so field-specific and customized toolbars remain
intact.

The shared client gets the content link from CMS edit context, checks assistant
availability, and requests an anti-forgery token and server-resolved content
language. Generation is an authenticated, anti-forgery-protected HTTP request.
The controller verifies edit access and resolves the branch language on the
server. Responses are previewed and sanitized for rich text; applying a result
uses the native editor APIs and does not directly save or publish content.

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

Supply it through runtime configuration, such as the `CheapskateAiTranslator__EncryptionKey` environment variable, a CI/CD secret transformation, or Azure Key Vault. Do not commit the actual encryption key to source control. Keep the same key available to every application instance and retain a secure backup. If a valid but different key is configured, the settings page remains available, identifies affected providers, and requires a replacement key; existing ciphertext is retained until the administrator replaces the key or deletes the provider configuration.

On the first use of version 2.1.0, previous provider configuration stores containing plaintext API keys are removed and AI translation is disabled until configured again. Re-enter each provider's information and API key in **Settings > AI Translator**.

### Property cloning and translation selection

Cloning a draft's source values and deciding which text to send to a provider are separate steps. Root language-specific properties are cloned even when AI translation is disabled; nested traversal and translation queuing occur only when AI translation is enabled.

#### Source and root-property checks

1. The source is loaded from its published master-language version. If none exists, the latest master-language version is used.
2. The target language version is created as a writable draft. If its name is empty, the source name is copied; a non-empty source name is queued when AI translation is enabled.
3. Root properties are considered from the target draft. A missing content type or property collection ends property copying for that content.
4. A root property is considered when it is not metadata or read-only and either is language-specific or contains a local nested value (`BlockData`, `IList<>`/`List<>`, or a POCO). Other shared, non-culture-specific root properties, including `ContentArea`, are not copied or translated.
5. The corresponding master property must exist and have a non-null value.
6. A passing value is cloned and assigned to the target draft.
7. A recognized `SelectOne` or `SelectMany` property is copied but is not queued for translation or nested traversal.
8. Otherwise, direct root text is queued only when its CMS property type is translatable, it is not the Commerce `CatalogContent` `SeoUri` property, its value is not a `ContentArea`, and the value is non-empty `string` or `XhtmlString` text that is not URL-like.
9. Nested-value inspection is performed independently of direct-text eligibility, provided the root value passed the checks above. This permits collections and local blocks whose CMS property type is not itself text to be inspected.

CMS types excluded from direct text translation include `PropertyDropDownList`, `PropertyUrl`, `PropertyDate`, `PropertyGuid`, `PropertyAppSettings`, `PropertyAppSettingsMultiple`, `PropertyCheckBoxList`, `PropertyLanguage`, `PropertyTimeSpan`, `PropertyBlob`, and `PropertySelector`.

#### Nested-value traversal

Local nested values are stored on their parent and do not require `[CultureSpecific]` on the property that contains them or on nested POCO properties. This applies to local `BlockData`, `IList<>`/`List<>`, POCO models, and CMS 13 `ExperienceData.UnstructuredData`. Scalar text leaves can be translated when writable and not a selection field. A `ContentArea` is different: a non-culture-specific root `ContentArea` is shared and is not assigned to a language draft or traversed for inline-block translation. Culture-specific content areas can be translated; shared linked content remains handled by the separate linked-content traversal.

Shared linked content is tracked by `ContentGuid` for each target-language traversal, preventing repeated processing when shared content references form a cycle. Local POCO, list, and block values are traversed as values of their parent and are not identity-tracked.

| Value encountered | Direct text handling | Descend/stop rule |
| --- | --- | --- |
| `PropertyData` | Queue its `.Value` when it is non-null text and the property is not metadata, read-only, or an excluded CMS property type. | Traverse `.Value` when the wrapper is otherwise eligible and either `IsLanguageSpecific` is true or its value is a local nested container. |
| `IList` or `IList<T>` | Visit each index. Queue non-empty `string`/`XhtmlString` items unless they look like URLs. | Inspect non-text items recursively. Lists may contain nested lists, `PropertyData`, local `BlockData`, or POCO items. |
| Local `IContent` | An item with `ContentLink.ID == 0` is local; inspect its CMS properties. | Direct scalar text and properties containing local nested containers may be non-culture-specific. Other nested values require `IsLanguageSpecific`. |
| Shared `IContent` | None through the containing property. | `ContentLink.ID != 0` stops nested traversal; process the shared item separately, such as through the selected linked-content/`ContentArea` flow. |
| `BlockData` | Queue eligible, non-empty text leaves even if the leaf property is not language-specific. Selection fields and excluded CMS property types are not translated. | Descend from an eligible field into a local nested container without requiring `IsLanguageSpecific`; other nested values require it. Nested `ContentArea` inline blocks retain their explicit CMS 13 path. |
| POCO/model property | Queue a non-empty text leaf only when it has a public getter and setter and is not marked `SelectOne`/`SelectMany`. | Inspect nested model values recursively without requiring `[CultureSpecific]`; selection properties are skipped. |
| `ContentArea` | Never translated as text. | A culture-specific property may traverse inline blocks using the dedicated `ContentArea[index].InlineBlock` path. A non-culture-specific root property is skipped to avoid saving a shared property on a non-master language; linked shared references remain in the separate linked-content traversal. |
| `ExperienceData` | No direct translation for the container. | `UnstructuredData`, its `ContentArea` items, and inline blocks use the explicit CMS 13 path and preserve their indexed path segments. |

POCO inspection stops for `null`, primitive, enum, other value types, `System.*`, and `EPiServer.*` values unless the value is handled explicitly as a list, CMS property, local content, block, `ContentArea`, or `ExperienceData`. Indexers, properties without public getters, and null property values are ignored. Neither POCO leaves nor properties introducing nested POCO values require `[CultureSpecific]`; each nested property still needs a public getter and must not be a selection property.

#### Writable-copy behavior

- A root value implementing `IList<T>` (including types that do not implement non-generic `IList`) is copied into a writable `List<T>`, and each list item is cloned.
- Root `PropertyData`, `BlockData`, or read-only values use `CreateWritableClone()` when available. Otherwise, root `ICloneable` values use `Clone()`; other values are retained.
- For list items, value types and strings are reused. `PropertyData`, `BlockData`, and read-only items use `CreateWritableClone()` when available; other `ICloneable` items use `Clone()`.
- Remaining reference-type list items use `MemberwiseClone()`. Public, non-indexed, publicly settable properties are examined: nested lists, `XhtmlString`, `BlockData`, `PropertyData`, and custom model objects receive recursive clone handling; unrecognized nested references are retained.

```mermaid
flowchart TD
    A[Source value] --> B{Root value implements IList or IList<T>?}
    B -- Yes --> C[Create writable List<T>]
    C --> D{More items?}
    D -- No --> L[Assign cloned value]
    D -- Yes --> E{Item null?}
    E -- Yes --> N[Keep null]
    E -- No --> F{Value type or string?}
    F -- Yes --> R[Reuse item]
    F -- No --> G{Writable CMS clone available?}
    G -- Yes --> H[CreateWritableClone]
    G -- No --> I{ICloneable?}
    I -- Yes --> J[Clone]
    I -- No --> K[MemberwiseClone and inspect public writable properties]
    K --> K1{Nested list, CMS value, or custom model?}
    K1 -- Yes --> K2[Recursively clone]
    K1 -- No --> K3[Retain nested reference]
    N --> M[Add to copied list]
    R --> M
    H --> M
    J --> M
    K2 --> M
    K3 --> M
    M --> D
    B -- No --> P{Writable CMS clone available?}
    P -- Yes --> P1[CreateWritableClone]
    P -- No --> Q{ICloneable?}
    Q -- Yes --> Q1[Clone]
    Q -- No --> Q2[Retain original reference]
    P1 --> L
    Q1 --> L
    Q2 --> L
```

#### Applying queued paths

The processor groups provider results by content and target language, loads a writable draft, then revalidates each path before mutation:

- Every CMS property must exist, not be metadata, and not be read-only. A shared `IContent` scalar leaf must be language-specific; an intermediate property may be non-culture-specific when its value is a local nested container. For local `BlockData` and local `IContent` (ID zero), scalar leaves and properties containing local nested containers may be non-culture-specific.
- A `PropertyData` wrapper must not be metadata or read-only. Continuing through `.Value` requires either `IsLanguageSpecific` or a local nested-container value.
- Each indexed path segment must parse and be in range. The target list must be writable and its item must currently be `string` or `XhtmlString`. Consecutive indexes support nested lists.
- A CLR/POCO intermediate must have a public getter and must not be a selection property; `[CultureSpecific]` is not required. A final CLR leaf must have a public setter, must not be a selection property, and must currently contain `string` or `XhtmlString`.
- A nested shared `IContent` object (non-zero ID and not the draft being updated) is rejected.
- `XhtmlString` is rebuilt as `XhtmlString`; plain text is assigned as `string`. Each mutated CMS `PropertyData` enclosing the change is marked modified, including collection properties.
- CMS 13 `ExperienceData.UnstructuredData` and `ContentAreaItem.InlineBlock` are handled explicitly during path navigation and are not treated as ordinary POCO properties.

Rejected individual paths are logged while other translations continue. The draft is saved once per content-language group when at least one path changes; a successful save updates the selected CMS project.

```mermaid
flowchart TD
    A[Root translated path] --> B{Path token kind?}
    B -- CMS property --> C{Exists, writable, non-metadata?}
    C -- No --> Z[Reject path]
    C -- Yes --> D{IsLanguageSpecific?}
    D -- Yes --> F[Record PropertyData for change tracking]
    D -- No --> E{Local leaf or local-container path?}
    E -- No --> Z
    E -- Yes --> F
    F --> G{Final text or descend?}
    G -- Final --> H{Current value is string or XhtmlString?}
    H -- No --> Z
    H -- Yes --> I[Assign translated value]
    G -- Descend --> B
    B -- List index --> J{Index valid and list writable?}
    J -- No --> Z
    J -- Yes --> K{Final index or nested item?}
    K -- Final --> H
    K -- Nested --> B
    B -- POCO property --> M{Public getter?}
    M -- No --> Z
    M -- Intermediate --> N{Not a selection property?}
    N -- No --> Z
    N -- Yes --> B
    M -- Final --> O{Public setter, non-selection, text value?}
    O -- No --> Z
    O -- Yes --> I
    B -- ExperienceData or InlineBlock --> P[Navigate explicit CMS 13 path]
    P --> B
    I --> Q[Mark enclosing PropertyData modified]
    Q --> R[Save once for content-language group]
```

## Installation and user guide

Install the package into the Optimizely CMS 13 web project:

```powershell
dotnet add .\YourCmsProject.csproj package Cheapskate.AITranslator --version 2.2.0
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
7. Check **Include child pages recursively** to process all descendant pages. Commerce catalog content is always skipped.
8. Check **Use AI translation after creating drafts** when AI translation is configured.
9. Optionally choose a translation tone and create the drafts.

Language creation always creates draft versions and never publishes content. Linked content and child pages are processed once per language when selected. Commerce catalog content is always excluded because Commerce manages its language versions. Drafts are linked to the selected project, and translated properties remain in that project. AI translation runs in persistent Hangfire jobs after draft creation; the dialog polls the job status and updates a progress bar as translation work finishes.

### Writing Assistant

#### Administrator setup

1. Open **Settings > AI Translator** as a CMS administrator.
2. Add and select a configured chat-completion provider: Gemini, GroqCloud, or a custom OpenAI-compatible provider. Azure Translator and DeepL do not support interactive chat completions.
3. Check **Enable Writing Assistant** and save. This setting is independent of **Enable AI translation**; background translation can remain disabled.

The assistant option is available only for a configured chat-completion provider. The server checks the current saved setting and provider capability for every request.

#### Editor guide

1. Open an editable content branch and focus a supported single-line text field, textarea, or `XhtmlString` TinyMCE field.
2. Open **Writing Assistant** from the field's assistant button.
3. Choose an action:
   - **Ask** opens a prompt box; enter an instruction and send it with the current field value.
   - **Translate** translates into the current content branch's language; no target-language picker is shown.
   - **Summarize**, **Elaborate**, **Shorten**, **Refine**, and **Check spelling & grammar** generate a result from the current value.
   - **Change tone** lets you choose Neutral, Humorous, Sarcastic, Formal, Academic, Casual, or Business before generating.
4. Review the result. Choose **Use result** to replace the field value or **Cancel** to leave it unchanged.
5. Save the content or let the site's normal auto-save workflow persist the changed value.

Generation does not save, publish, or modify other fields. If the field changes while the request is running, the assistant warns before replacing the newer value. Rich-text responses are sanitized and applied through TinyMCE's undo and change APIs. See the [Writing Assistant guide](docs/writing-assistant.md) for complete implementation details.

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
