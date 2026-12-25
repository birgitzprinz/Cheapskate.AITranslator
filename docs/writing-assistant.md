# Writing Assistant

The Writing Assistant provides on-demand text editing actions inside Optimizely
CMS 12 edit view. It is an optional editor feature, separate from background AI
translation. Generated text is previewed first and is only applied after the
editor chooses **Use result**.

## Requirements and enablement

- Optimizely CMS 12 with the edit UI.
- A configured, selected chat-completion provider: Gemini, GroqCloud, or a
  custom OpenAI-compatible provider. Azure Translator and DeepL use native
  translation APIs and are not supported by this feature.
- **Enable Writing Assistant** checked in **Settings > AI Translator**.
  **AI translation** can remain disabled; the two settings are independent.
- The CMS TinyMCE package for `XhtmlString` rich-text fields.

The assistant control is available for supported single-line string fields,
`UIHint.Textarea` fields, and `XhtmlString` fields rendered by the CMS TinyMCE
editor. The button is not attached to disabled or read-only editor controls.

## User guide

1. Open a content item and language branch that you can edit.
2. Select the **Writing Assistant** control beside a text field or inside the
   TinyMCE editing area.
3. Choose an action:
   - **Ask** opens a prompt box. Enter an instruction and select **Send**.
   - **Translate** translates into the current content branch's language.
   - **Summarize**, **Elaborate**, **Shorten**, **Refine**, and
     **Check spelling & grammar** run immediately on the field's current text.
   - **Change tone** opens a tone submenu; choose a tone to generate a rewrite.
4. Review the result. Select **Cancel** or close the dialog to discard it.
   Select **Use result** to apply it to the editor.
5. The editor receives the value/change notification through its normal widget
   API. Save or let the site's normal auto-save workflow persist the changed
   content.

The assistant itself does not save, publish, or create a language branch. If
the field changes while generation is running, the user is asked before the
generated result can replace the newer value. Provider quota, rate-limit, and
network failures are reported without changing the field.

For `XhtmlString`, the generated result is treated as HTML. The preview and
application use a sanitizer that retains supported formatting elements,
removes unsafe elements and attributes, and allows only `http`, `https`, and
`mailto` link protocols.

## Optimizely editor integration

### Editor descriptors

`AiAssistantEditorDescriptors.cs` registers the client editor classes through
Optimizely's `EditorDescriptorRegistration` mechanism:

| Property/editor | Descriptor behavior | Client editor |
| --- | --- | --- |
| `string` | Overrides the default string descriptor | `cheapskate/AiAssistantTextEditor` |
| `string` with `UIHint.Textarea` | Extends the CMS textarea descriptor and keeps its metadata | `cheapskate/AiAssistantTextareaEditor` |
| `XhtmlString` | Extends the base XhtmlString descriptor | `cheapskate/AiAssistantTinyMceEditor` |

The text wrapper derives from Dijit's `ValidationTextBox`; the textarea wrapper
derives from Optimizely's `epi/shell/widget/ValidationTextarea`. Both mix in
Optimizely's `_ContentContextMixin` and the shared `AiAssistantEditorMixin`.
This keeps the native editor's validation, value handling, and CMS metadata,
while adding a small button next to the field.

### TinyMCE wrapper

The rich-text editor wrapper derives from Optimizely's
`epi-addon-tinymce/Editor`. After TinyMCE is initialized, it adds the assistant
control to the editor's `.tox-edit-area`. It does **not** register a TinyMCE
toolbar plugin or change the toolbar configuration. This preserves the CMS
toolbar selected for each property, including site-specific toolbar
customizations.

### Context, requests, and authorization

The wrappers use the CMS content-context mixin to obtain the edited content
link. The shared client requests `/api/cheapskate/ai-translator/assistant/availability`
to check provider/setting availability and obtain the anti-forgery token. When
given the content link, that endpoint also resolves the editable branch's
language for the Translate menu label. Translate uses that server-resolved
language rather than a language chosen by the browser.

Generation is an authenticated POST to
`/api/cheapskate/ai-translator/assistant`. The controller validates the
anti-forgery token, loads the requested content branch, checks the current
user's edit access, and resolves the branch language. The service validates the
action, format, prompt and source lengths, and the configured input-token
limit before calling the selected chat-completion provider.

These are interactive HTTP requests, not Hangfire jobs. The assistant does not
persist the request or result in the CMS job store, and the editor is not
modified until the user applies the preview.

### Applying results

For string and textarea fields, the adapter updates the native widget's value,
validates it, restores focus, and calls the widget's change callback after the
review dialog closes. This marks the editor value as changed so the CMS's
normal save workflow can process it.

For TinyMCE, the adapter applies the sanitized HTML inside an undo transaction,
fires TinyMCE's input and change events, and restores editor focus. The
assistant does not bypass the editor APIs or write directly to CMS storage.

## Related documentation

- The [package user guide](../nuget/README.md) covers installation, provider
  setup, translation drafts, and using the assistant.
- The [CMS manual verification checklist](ai-assistant-manual-verification.md)
  lists host-site checks for editor rendering, TinyMCE, authorization, and
  provider failures.
