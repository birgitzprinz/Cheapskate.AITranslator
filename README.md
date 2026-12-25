# Cheapskate.AITranslator

<img src="assets/skate-icon.svg" alt="Cheapskate AI Translator skate icon" width="128" />

Optimizely CMS 12 add-on for creating draft language versions and optionally translating language-specific content with Google Gemini, GroqCloud, Azure Translator, DeepL, or a custom OpenAI-compatible provider.

## Repository scope

This README is the developer and maintainer documentation for the repository. The NuGet package ships a shorter user-facing guide from [nuget/README.md](nuget/README.md).

## Requirements and compatibility

- .NET 8.
- Optimizely CMS 12.x only. The package dependency range is `>= 12.0.0` and `< 13.0.0`.
- A CMS application with Shell UI and edit UI packages enabled.
- At least one configured site language for target language branches.
- An API key for the selected provider when AI translation is enabled.

CMS 13 is intentionally not supported by this branch because CMS 13 changed the `@Html.CreatePlatformNavigationMenu()` API. CMS 13 support will be developed in a separate branch and package line.

## Release version

The current stable release is **1.2.1**.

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
- Provides the optional **Writing Assistant** for single-line text, textarea, and TinyMCE rich-text fields, with generated results previewed before use.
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
    EditFields[CMS text and rich-text editors] --> Assistant[AI Assistant dialog]
    Assistant --> AssistantController[AiAssistantController]
    AssistantController --> Provider
    AssistantController --> Repository
```

### Main components

- `Controllers/LanguageVersionCreatorController.cs`: authenticated API endpoints for localizability, options, creation, and translation status.
- `Services/LanguageVersionCreationService.cs`: resolves target cultures, creates draft branches, copies properties, optionally traverses linked content, and queues translation work.
- `Services/AiTranslationJobQueue.cs`: persists work and enqueues Hangfire jobs using only an opaque job ID.
- `Services/AiTranslationJobProcessor.cs`: resumes from durable translation checkpoints, batches unfinished work, and saves each content-language branch once.
- `Services/AiTranslationJobStore.cs`: persists job payloads, translated results, and progress in Optimizely Dynamic Data Store.
- `Services/TranslationProviderClients.cs`: provider-specific HTTP clients and the shared OpenAI-compatible chat-completions implementation.
- `Controllers/AiTranslationSettingsController.cs`: administrator settings page and provider-default handling.
- `Controllers/AiAssistantController.cs`: authenticated, anti-forgery-protected assistant requests with per-content edit authorization and language resolution.
- `Services/AiAssistantService.cs`: server-owned action prompts, request limits, and interactive provider generation.
- `Infrastructure/Episerver/AiAssistantEditorDescriptors.cs`: Optimizely editor descriptor registrations that retain the CMS native text, textarea, and XhtmlString editor behavior.
- `ClientResources/AiAssistantEditorMixin.js` and `ClientResources/AiAssistantTinyMceEditor.js`: Dojo wrappers that add the assistant control to native editors without changing per-field TinyMCE toolbar settings.
- `ClientResources/commands/CreateLanguageVersionsCommand.js`: editor command and i18n-backed tooltip.
- `ClientResources/AiAssistantClient.js`: reusable assistant menu, preview dialog, request handling, and safe apply behavior for text and TinyMCE editors.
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

### Interactive AI Assistant

The optional **Enable Writing Assistant** setting is separate from **AI translation**.
It is available when the selected, configured provider supports chat completion.
The assistant supports Ask, Translate, Summarize, Elaborate, Shorten, Refine,
Check spelling & grammar, and Change tone. The string and textarea widgets wrap
Optimizely's native editors; the XhtmlString widget wraps Optimizely's TinyMCE
editor and places the control in its editing area instead of registering a
toolbar plugin. This preserves existing per-property TinyMCE toolbar settings.

The editor submits one interactive request to
`/api/cheapskate/ai-translator/assistant`; the server resolves the edited
content branch's language and checks edit access. Results stay in a review
dialog until **Use result** is selected. The assistant does not save or publish
content and does not use Hangfire. See the [Writing Assistant guide](docs/writing-assistant.md)
for the user workflow, widget integration, and security details.

  ### Property cloning and translation selection

  The flow below documents the behavior in `LanguageVersionCreationService` and
  `AiTranslationJobProcessor`. Cloning a draft's source values and deciding which
  text to send to a provider are separate steps: eligible root properties are
  copied even when AI translation is disabled.

  #### Source and draft selection

  1. The source content is loaded from its published master-language version. If
     no published master version exists, the latest master-language version is
     used.
  2. The target language branch is created as a draft and made writable.
  3. If the target name is empty, the source name is copied. When AI translation
     is enabled, a non-empty source name is also queued as a translation item.
  4. Root properties are examined from the target branch. A missing content type
     or property collection ends property copying for that content.

  #### Root content-property rules

  Each root property is considered only when its target-side CMS `PropertyData`
  is language-specific, not metadata, and not read-only. Properties failing any
  of these checks are neither copied nor translated.

  For each property that passes:

  1. If its content-type property is marked with a recognized `SelectOne` or
     `SelectMany` selection attribute, the property is skipped entirely.
  2. If the corresponding master property is missing or its value is `null`, it
     is skipped.
  3. Otherwise, its value is cloned and assigned to the target draft.
  4. If AI translation is disabled, processing stops for that value.
  5. If AI translation is enabled, the value is checked for direct translation.
     The direct text is queued only when all of these are true:
     - The property is not one of the non-translatable CMS property types:
       `PropertyDropDownList`, `PropertyUrl`, `PropertyDate`,
       `PropertyAppSettings`, `PropertyAppSettingsMultiple`,
       `PropertyCheckBoxList`, `PropertyLanguage`, `PropertyTimeSpan`,
       `PropertyBlob`, or `PropertySelector`.
     - It is not the Commerce `CatalogContent` `SeoUri` property.
     - Its value is not a `ContentArea`.
     - Its value is a non-empty `string` or `XhtmlString`, and is not detected as
       a URL.
  6. Independently of the direct-text checks above, the nested-value collector is
     run for a non-null property value when AI translation is enabled. Selection
     properties have already been skipped; nested values then follow the rules
     below.

  #### Nested-value rules

  “Local” values are stored as part of the parent property's value: `BlockData`,
  list items, and POCOs. Their direct text leaves can be translated without their
  own culture-specific marker. The root content property that contains a local
  value must pass the root language-specific check above. Nested CMS properties
  still require `IsLanguageSpecific` to descend through their `.Value`; once
  traversal is inside a POCO, nested POCO properties do not require
  `[CultureSpecific]` (selection properties remain excluded).

  | Value encountered | Direct text handling | Conditions for descending into its value |
  | --- | --- | --- |
  | `PropertyData` | Its `.Value` is queued if it is non-empty text and the property is not metadata, read-only, or one of the non-translatable property types. | Continue into `.Value` only when the property can be translated and `IsLanguageSpecific` is true. |
  | `IList` or `IList<T>` | Each non-empty `string` or `XhtmlString` item is queued using an indexed path such as `Items[0]`; URL-like strings are skipped. | Each non-text item is inspected recursively. Lists may contain nested lists, `PropertyData`, local blocks, or POCO items. |
  | Nested `IContent` | An item with `ContentLink.ID != 0` is shared content and is not traversed through this parent path. An item with ID zero is treated as local; its direct text fields follow the CMS property checks below. | Local content properties are traversed only when the containing CMS property is otherwise eligible and `IsLanguageSpecific` is true. Shared content must be processed as its own content item, for example through the separately enabled `ContentArea` traversal. |
  | `BlockData` | A non-empty text value is queued when its property is not metadata, read-only, a recognized selection property, or a non-translatable CMS property type. A block's own scalar fields do not need `IsLanguageSpecific`. | A block property that introduces another list, block, POCO, or other nested value must be eligible and `IsLanguageSpecific`. `ContentArea` is not traversed by this collector. |
  | POCO/model object | Inspection is enabled for list items and recursively inspected models. A direct `string` or `XhtmlString` field is queued only when it has a public getter and public setter and is not marked with a recognized `SelectOne`/`SelectMany` attribute. | The model property's value is traversed when it is not a selection property; `[CultureSpecific]` is not required. A public getter is required; the nested container itself need not have a public setter. |

  POCO inspection stops for `null`, `ContentArea`, primitive, enum, other
  value-type, `System.*`, and `EPiServer.*` values (except for the explicitly
  handled list, CMS property, local content, and `BlockData` cases above).
  Indexers, properties without public getters, and `null` property values are
  skipped. Neither POCO leaves nor properties introducing nested POCO values
  require `[CultureSpecific]`.

  `ContentArea` and `ContentReference` values are not translated as text. Linked
  content is handled separately by `TraverseContentAreas()` when the editor
  selects the corresponding option. A referenced content item with a non-zero
  content ID is not treated as a local nested object.

  #### Writable-copy behavior

  - A root value implementing `IList<T>` (including implementations that do not
    implement non-generic `IList`) is copied into a writable `List<T>`. Each item
    is passed through the list-item clone rules.
  - A `PropertyData` or `BlockData` value, or a value reporting `IsReadOnly`,
    uses `CreateWritableClone()` when available.
  - Otherwise, a root `ICloneable` value uses `Clone()`; other root values are
    retained as-is.
  - For list items, value types and strings are reused; CMS `PropertyData` and
    `BlockData` values and read-only values use `CreateWritableClone()` when
    available; other `ICloneable` values use `Clone()`.
  - Remaining reference-type list items use `MemberwiseClone()`. Public,
    non-indexed, publicly settable properties are then considered: nested lists,
    `XhtmlString`, `BlockData`, `PropertyData`, and custom model objects receive
    the corresponding recursive clone handling; other values are retained.
    `MemberwiseClone()` is shallow for unrecognized reference types, so nested
    mutable framework objects not covered by those cases may still be shared.

  ```mermaid
  flowchart TD
      A[Source value] --> B{Root value implements IList or IList<T>?}
      B -- Yes --> C[Create writable List<T> copy]
      C --> D{Another list item?}
      D -- No --> L[Assign cloned value to target property]
      D -- Yes --> D1{List item is null?}
      D1 -- Yes --> D0[Keep null]
      D1 -- No --> E{Item is value type or string?}
      E -- Yes --> E0[Reuse item]
      E -- No --> F{CreateWritableClone exists and item is PropertyData, BlockData, or read-only?}
      F -- Yes --> F0[Call CreateWritableClone]
      F -- No --> G{Item implements ICloneable?}
      G -- Yes --> G0[Call Clone]
      G -- No --> H[MemberwiseClone item]
      H --> H0[Inspect public non-indexed properties with public getter and setter]
      H0 --> H1{Nested value is a supported list, CMS value, or custom model?}
      H1 -- Yes --> H2[Recursively clone that value]
      H1 -- No --> H3[Retain nested value]
      D0 --> I[Add item to copied list]
      E0 --> I
      F0 --> I
      G0 --> I
      H2 --> I
      H3 --> I
      I --> D
      B -- No --> J{CreateWritableClone exists and root is PropertyData, BlockData, or read-only?}
      J -- Yes --> J0[Call CreateWritableClone]
      J -- No --> K{Root implements ICloneable?}
      K -- Yes --> K0[Call Clone]
      K -- No --> K1[Retain original reference]
      J0 --> L
      K0 --> L
      K1 --> L
  ```

  #### Applying translated paths

  After provider results are checkpointed, the processor groups work by content
  and target language, loads the draft branch, and creates a writable clone. Each
  queued property path is revalidated before mutation:

  - A CMS property must exist, not be metadata, and not be read-only. For shared
    `IContent` (non-zero content ID), every translated property must be
    language-specific. For local `BlockData` and local `IContent` (ID zero), a
    final scalar leaf may be non-culture-specific, but an intermediate property
    used to reach a nested value must be language-specific.
  - A `PropertyData` wrapper must not be metadata or read-only. If traversal
    continues through its `.Value`, the wrapper must be language-specific; a
    final local `.Value` leaf does not need that marker.
  - A list index must parse, be in range, and target a writable list. This also
    applies to nested lists; after selecting a list item that is itself a list,
    the next list index is allowed to update that inner list.
  - A CLR/POCO intermediate property must have a public getter and must not be a
    selection property; `[CultureSpecific]` is not required. A final CLR leaf must
    have a public setter, must not be a selection property, and must currently
    contain a `string` or `XhtmlString`.
  - A nested shared `IContent` object (non-zero ID and not the draft being
    updated) is rejected; it must be processed as its own content.

  `XhtmlString` translations are rebuilt as `XhtmlString`; other accepted text is
  assigned as `string`. Individual rejected or failing paths are logged while
  remaining results continue. The draft is saved once per content-language group
  if at least one path changed; if none changed, the group is marked applied
  without a save. A successful save updates the CMS project when the work item
  belongs to one.

  ```mermaid
  flowchart TD
      A[Load published master-language content] --> B{Published master exists?}
      B -- No --> C[Use latest master-language version]
      B -- Yes --> D[Use published master-language version]
      C --> E[Create writable target-language draft]
      D --> E
      E --> F{Target property: language-specific, non-metadata, writable?}
      F -- No --> F0[Skip property]
      F -- Yes --> G{Recognized SelectOne or SelectMany?}
      G -- Yes --> G0[Skip property entirely]
      G -- No --> H{Master property exists and value is non-null?}
      H -- No --> H0[Skip property]
      H -- Yes --> I[Clone source value and assign to draft]
      I --> J{AI translation enabled?}
      J -- No --> F
      J -- Yes --> K{Direct text passes property type and exclusion checks?}
      K -- No --> M[Nested-value inspection]
      K -- Yes --> L{Non-empty string or XhtmlString and not URL?}
      L -- Yes --> N[Queue root property path]
      L -- No --> M
      N --> M
      M --> O{Value kind?}
      O -- PropertyData --> P[Queue eligible text Value]
      P --> P1{Continue into Value?}
      P1 -- Yes --> P2[Only if writable, non-metadata, translatable and language-specific]
      P1 -- No --> F
      O -- IList or IList<T> --> Q[Visit each index]
      Q --> Q1{Item is non-empty text and not URL?}
      Q1 -- Yes --> Q2[Queue indexed path]
      Q1 -- No --> Q3[Inspect item recursively]
      O -- Nested IContent --> R{ContentLink ID is zero?}
      R -- No --> R0[Stop; shared content is processed separately]
      R -- Yes --> S[Inspect local CMS properties]
      O -- BlockData --> T[Inspect local CMS properties]
      O -- POCO --> U{Inspection enabled and model type allowed?}
      U -- No --> F
      U -- Yes --> V[Inspect public, non-indexed properties with values]
      V --> V1{Selection property?}
      V1 -- Yes --> F
      V1 -- No --> V2{Writable string or XhtmlString leaf?}
      V2 -- Yes --> V3[Queue leaf; leaf need not be CultureSpecific]
      V2 -- No --> V4{Nested value and not a selection property?}
      V4 -- Yes --> Q3
      V4 -- No --> F
      S --> W{Property eligible for direct text?}
      T --> W
      W -- Yes --> W1[Queue text leaf]
      W -- No --> W2[Do not queue leaf]
      W1 --> W3{Nested container and property is language-specific?}
      W2 --> W3
      W3 -- Yes --> Q3
      W3 -- No --> F
      P2 --> O
      Q3 --> O
      Q2 --> X[Provider translates queued items]
      W1 --> X
      V3 --> X
      X --> Y[Load writable draft clone and resolve each path]
      Y --> Z{Path passes apply-time checks?}
      Z -- No --> Z0[Log and skip that path]
      Z -- Yes --> Z1[Mutate leaf or list item]
      Z0 --> AA{Any path changed in group?}
      Z1 --> AA
      AA -- No --> AB[Mark applied; do not save]
      AA -- Yes --> AC[Save once per content-language group]
      AC --> AD[Update project item when applicable]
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

On the first use of version 1.1.0, previous provider configuration stores containing plaintext API keys are removed and AI translation is disabled until configured again. Re-enter each provider's information and API key in **Settings > AI Translator**.

## Installation and user guide

Install the package into the Optimizely CMS web project:

```powershell
dotnet add .\YourCmsProject.csproj package Cheapskate.AITranslator --version 1.2.1
dotnet restore .\YourCmsProject.csproj
dotnet build .\YourCmsProject.csproj
```

Restart the CMS application after installation. The package registers the protected client module and adds **AI Translator** under the CMS Settings menu.

1. Sign in as a CMS administrator and open **Settings > AI Translator**.
2. Add one or more provider configurations (one per provider), select the provider to use, enable **AI translation**, and save.
3. Open localizable content in the editor and select the skate icon command **Create Language Versions**.
4. Choose all missing languages or one specific language.
5. Optionally add the generated drafts to an existing CMS project or create a project for this batch.
6. Check **Include linked contents** to create and translate non-catalog content referenced from `ContentArea` properties.
7. Check **Include child pages recursively** to process all descendant pages.
8. Check **Use AI translation after creating drafts** when AI translation is configured.
9. Optionally choose a translation tone and create the drafts.

Language creation always creates draft versions and never publishes content. Linked content and child pages are processed once per language when selected. Commerce content inheriting from `CatalogContentBase` is always skipped because Commerce manages those language versions. Drafts are linked to the selected project, and translated properties remain in that project. AI translation runs in persistent Hangfire jobs after draft creation; the dialog polls the job status and updates a progress bar as translation work finishes.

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
