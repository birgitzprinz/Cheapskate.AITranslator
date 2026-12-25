# Release notes

## 1.2.0

- Add provider-specific AI translation settings with one editable configuration
  per provider, active-provider selection, and migration of legacy settings.
- Create language drafts in existing or newly created CMS projects, optionally
  traverse linked content and descendant pages, and skip Commerce catalog
  content managed by Commerce.
- Run AI translation in persistent Hangfire jobs with durable checkpoints,
  resumable retries, live progress reporting, and an administrator dashboard
  for job inspection and recovery.
- Add the optional Writing Assistant for string, textarea, and TinyMCE
  rich-text fields, with Ask and predefined editing actions, tone selection,
  preview-before-apply, and no automatic save or publish.
- Wrap Optimizely's native editor widgets to preserve validation and
  per-property TinyMCE toolbar settings; protect assistant requests with
  anti-forgery validation and content edit authorization.
- Improve nested-property traversal, translation batching, provider error
  handling, and writable cloning for CMS content and editor values.
- Encrypt provider API keys at rest and document installation, configuration,
  user workflows, and editor integration.

## 1.1.3

- Allow nested POCO traversal and translation application without `[CultureSpecific]` on nested POCO properties, while retaining culture-specific gates on root content properties and CMS property traversal.
- Add regression tests for collecting and applying translations through non-culture-specific POCO properties.

## 1.1.2

- Translate text in nested `IList<>`/`List<>`, `PropertyData`, local `BlockData`, and POCO values while requiring culture-specific opt-in on each property that introduces a nested container.
- Apply translations to nested list items, mark enclosing CMS properties modified so collection changes are persisted, and preserve the culture-specific restrictions for shared CMS content.
- Recover from provider API keys that cannot be decrypted: show affected configurations, require administrators to enter replacement keys, and preserve the existing ciphertext until replacement or deletion.
- Document property cloning, selection, nested traversal, and apply-time validation.

## 1.1.1

- Only queue and apply culture-specific, writable, non-metadata properties. Skip ineligible queued items to prevent CMS save failures for shared properties such as `Phone`.

## 1.1.0

Versions 1.0.11 through 1.0.20 were development versions and were not published. Their changes are consolidated in this first published release.

- Configure one editable settings row per AI translation provider and select the active provider.
- Create language drafts in an existing CMS project or create a timestamped project for the batch; optionally traverse child pages and linked content, with Commerce catalog content excluded by default.
- Run translations as persistent SQL-backed Hangfire jobs with resumable checkpoints and live progress; provide administrator access to inspect failures and requeue failed jobs.
- Improve provider request limits, validation, quota handling, and response processing; avoid automatic retries for quota/rate-limit failures and suppress model reasoning where supported.
- Preserve code, markup, identifiers, proper names, legal references, and standardized tokens in translations.
- Encrypt provider API keys at rest with AES-256-GCM using a runtime-configured Base64-encoded 32-byte key. Existing plaintext provider settings are removed on initialization, so provider information and API keys must be entered again.
- Document secure encryption-key provisioning, API-key management, Hangfire setup, and free-tier usage guidance.
