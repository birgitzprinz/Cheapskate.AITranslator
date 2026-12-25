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

For `XhtmlString`, the assistant edits text nodes while treating HTML tags and
attributes as immutable. Images are represented by protected placeholders
during generation and restored for the preview; link destinations are also
protected and restored from the original field when the corresponding markup
remains. Responses are not rejected when the model changes or omits protected
structure; the sanitized result is shown in the review dialog so the editor can
decide whether to apply it. The preview sanitizer retains supported formatting
and image elements and restores source attributes when the structure matches,
including image dimensions and `data-*` values. Existing user-facing text attributes such as `title` and
`alt` may be edited. Unsafe attributes are removed, and links allow only
`http`, `https`, `mailto`, and `tel` protocols.

The sanitizer supports these passive rich-text elements: `a`, `abbr`,
`acronym`, `address`, `article`, `aside`, `b`, `bdi`, `bdo`, `big`,
`blockquote`, `br`, `caption`, `center`, `cite`, `code`, `col`, `colgroup`,
`data`, `dd`, `del`, `details`, `div`, `dl`, `dt`, `em`, `figcaption`,
`figure`, `font`, `footer`, `h1`–`h6`, `header`, `hr`, `i`, `img`, `ins`,
`kbd`, `li`, `main`, `mark`, `meter`, `ol`, `p`, `picture`, `pre`,
`progress`, `q`, `rp`, `rt`, `ruby`, `s`, `samp`, `section`, `small`,
`source`, `span`, `strong`, `sub`, `summary`, `sup`, `table`, `tbody`, `td`,
`tfoot`, `th`, `thead`, `time`, `tr`, `tt`, `u`, `ul`, `var`, and `wbr`.

Allowed global attributes are `class`, `id`, `dir`, `lang`, `role`, `title`,
`placeholder`, `width`, `height`, `translate`, safe `style`, valid `aria-*`,
and valid `data-*`. Additional attributes are limited by element:

- Links: `href`, `hreflang`, `rel`, `target`, and `type`; targets are limited to
  `_self` and `_blank`, with only recognized `rel` tokens.
- Images and picture sources: `src`, `srcset`, `sizes`, `alt`, `width`,
  `height`, `loading`, `decoding`, `media`, and `type` where supported.
- Tables: table border/spacing/summary/width; cell alignment, dimensions,
  headers, scope, and span; column span/width.
- Lists and semantic content: ordered-list start/reversed/type, list-item
  value, `time`/`del`/`ins` date metadata, quote citations, `data` value,
  `meter`/`progress` values, and the limited legacy `font`, `hr`, and
  `details` attributes.

Inline styles are restricted to `background-color`; border, border-side,
border-color/style/width, border-collapse, border-radius, and border-spacing;
color and font-family/size/style/variant/weight; width/height and min/max
dimensions; letter/word spacing and line-height; margin and padding; table
layout; text alignment, decoration, indent, and transform; vertical alignment;
white-space, word-break, overflow-wrap; list-style position/type; and
caption-side. Positioning and external-resource CSS are excluded.

All `on*` event handlers, `srcdoc`, unapproved attributes, and unsafe URLs are
removed. The sanitizer discards `applet`, `audio`, `base`, `button`, `canvas`,
`embed`, `form`, `frame`, `frameset`, `iframe`, `input`, `link`, `math`, `meta`,
`object`, `option`, `portal`, `script`, `select`, `style`, `svg`, `template`,
`textarea`, and `video`, including their contents. Unknown elements are
unwrapped; their attributes are not kept.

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
