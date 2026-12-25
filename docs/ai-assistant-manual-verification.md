# Writing Assistant: CMS 12 verification checklist

The repository's automated tests cover request validation, prompt construction,
provider generation, cancellation, capability checks, and endpoint security
metadata. A running CMS 12 site is required to verify the editor integration.

## Setup

- Install the add-on in a CMS 12 site with the CMS edit UI and TinyMCE enabled.
- Configure the required `CheapskateAiTranslator:EncryptionKey`.
- Configure a Gemini, GroqCloud, or custom OpenAI-compatible provider.
- Select that provider, enable **Enable Writing Assistant**, and leave **AI
  translation** disabled to verify that the two features are independent.
- Open a content item in a language branch the current user can edit.

## String editors

- Confirm the control appears on string properties (single-line and
  `UIHint.Textarea`) and not on unrelated CMS controls such as the comment
  placeholder.
- Confirm each field control shows the Cheapskate icon and that typed text is
  not obscured by the icon.
- Confirm a standard single-line string editor displays an accessible
  **Writing Assistant** control at the input's trailing edge.
- Confirm a standard multiline string editor displays the control at its
  lower-right edge without covering the resize affordance.
- Confirm the Translate menu item names the current content language.
- Confirm Change tone opens its tone choices beside the still-visible main
  action menu.
- Confirm every action and tone menu item displays an icon.
- Run Ask and a predefined action; verify a loading overlay appears while the
  request is pending and disappears on completion or failure.
- Confirm password, hidden, selection, URL, and non-text editors are unchanged.
- Use keyboard navigation to focus the control, open the action menu, select
  each action, and close with Escape.
- Verify Ask requires a prompt; its response appears only in the review dialog.
- Verify each predefined action and each of the seven tone choices generates a
  preview. Cancel and dialog close must leave the field unchanged.
- Choose **Use result** and verify the editor becomes dirty and the new value is
  retained through the normal CMS save workflow.
- Change a field while a response is pending; verify applying the response
  requires explicit confirmation before replacing the newer value.

## TinyMCE rich-text editor

- Confirm the Writing Assistant control appears inside the TinyMCE editing
  area when the feature is enabled and a chat provider is configured.
- Confirm the control displays the Writing Assistant icon and does not cover
  the status bar or resize handle.
- Confirm the control is unavailable when the feature is disabled.
- Run Ask, each predefined action, and Change tone; verify the generated
  response is reviewed before application.
- Apply a response containing formatted markup and verify TinyMCE retains valid
  formatting, filters unsupported markup, marks the field dirty, and preserves
  normal undo behavior.
- Cancel while a request is pending and verify the field remains unchanged.
- Verify the site's existing TinyMCE toolbar configuration and plugins remain
  unchanged; the assistant does not add a toolbar plugin.

## Provider, security, and errors

- Select Azure Translator and DeepL in settings; confirm the assistant setting
  is hidden and the editor controls are unavailable. Switch back to a chat
  provider and confirm the saved assistant preference is preserved.
- Disable **Enable Writing Assistant** and verify the UI control is unavailable and
  direct POST requests are rejected.
- Confirm an editor without edit access cannot generate a response for the
  content item.
- Confirm requests without the antiforgery header are rejected.
- Configure a non-default `AntiforgeryOptions.HeaderName` in the host and
  confirm the assistant and provider-settings requests use that header.
- Exercise HTTP 429/provider quota, other provider errors, and a network
  failure; verify actionable quota text or a generic failure is shown and the
  field remains unchanged.
- Verify translation results use the content branch's language, not a
  client-selected language.

## Known verification boundary

CMS editor rendering and TinyMCE behavior are not exercised by the local unit
test project. In particular, verify the host site's exact Dojo widget classes,
TinyMCE package registration, and toolbar customization before release. The
assistant wraps the built-in CMS text, textarea, and TinyMCE editor widgets;
verify host-specific editor customizations remain intact.
