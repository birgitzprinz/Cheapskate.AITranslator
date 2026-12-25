define([
    "dojo/_base/declare",
    "dijit/form/ValidationTextBox",
    "epi-cms/_ContentContextMixin",
    "cheapskate/AiAssistantEditorMixin"
], function (declare, ValidationTextBox, _ContentContextMixin, withAssistant) {
    return declare("cheapskate/AiAssistantTextEditor", [ValidationTextBox, _ContentContextMixin], withAssistant("PlainText"));
});
