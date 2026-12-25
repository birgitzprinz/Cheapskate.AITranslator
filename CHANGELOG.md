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
