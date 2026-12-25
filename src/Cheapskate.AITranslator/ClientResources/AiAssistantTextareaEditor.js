define([
    "dojo/_base/declare",
    "epi/shell/widget/ValidationTextarea",
    "epi-cms/_ContentContextMixin",
    "cheapskate/AiAssistantEditorMixin"
], function (declare, ValidationTextarea, _ContentContextMixin, withAssistant) {
    return declare(
        "cheapskate/AiAssistantTextareaEditor",
        [ValidationTextarea, _ContentContextMixin],
        withAssistant("PlainText"));
});
