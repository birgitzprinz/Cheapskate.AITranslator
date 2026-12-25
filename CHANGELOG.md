# Release notes

## 2.2.0

- Port the optional Writing Assistant to CMS 13 with independent administrator enablement, chat-completion provider support, protected requests, and preview-before-apply for supported string, textarea, and TinyMCE editors.
- Wrap Optimizely's native Dojo text, textarea, and TinyMCE editors while preserving validation, value/change behavior, and per-field toolbar configuration.
- Preserve rich-text structure and images; protect link destinations and source attributes, including image dimensions and `data-*` values. Support a safe set of rich-text elements, attributes, inline styles, and `http`, `https`, `mailto`, and `tel` links while excluding active or unsafe markup.
- Leave shared non-culture-specific `ContentArea` properties unchanged on language branches while continuing to traverse linked content.
- Exclude Commerce catalog content from language-version creation and linked-content traversal; disable the command for catalog content.
- Support writable cloning for inherited and proxy-backed content, and document administrator setup, editor workflows, and Dojo integration.

## 2.1.1

- Translate nested `IList<>`/`List<>`, `PropertyData`, local `BlockData`, and POCO values without requiring `[CultureSpecific]` on local container or POCO properties; inspect writable clones, apply indexed results, and mark enclosing CMS properties modified.
- Skip non-culture-specific root `ContentArea` properties on language drafts to avoid attempting to save shared content-area values.
- Recover from provider API keys that cannot be decrypted by identifying affected configurations and requiring replacement keys without losing the saved settings page.
- Document property cloning, selection, nested traversal, and apply-time validation while retaining CMS 13 `ExperienceData` and inline-block support.

## 2.1.0

Ports the CMS 12 (1.x) feature set to the CMS 13 (2.x) line while retaining the CMS 13 `ExperienceData` translation support introduced in 2.0.1.

- Configure one editable settings row per AI translation provider and select the active provider.
- Create language drafts in an existing CMS project or create a timestamped project for the batch; optionally traverse child pages and linked content, with Commerce catalog content excluded by default.
- Run translations as persistent SQL-backed Hangfire jobs with resumable checkpoints and live progress; provide administrator access to inspect failures and requeue failed jobs.
- Improve provider request limits, validation, quota handling, and response processing; avoid automatic retries for quota/rate-limit failures and suppress model reasoning where supported.
- Preserve code, markup, identifiers, proper names, legal references, and standardized tokens in translations.
- Only queue and apply culture-specific properties, avoiding CMS save failures for shared properties such as `Phone`.
- Encrypt provider API keys at rest with AES-256-GCM using a runtime-configured Base64-encoded 32-byte key. Existing plaintext provider settings are removed on initialization, so provider information and API keys must be entered again.
- Document secure encryption-key provisioning, API-key management, Hangfire setup, and free-tier usage guidance.
