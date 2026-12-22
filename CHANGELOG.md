# Release notes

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
