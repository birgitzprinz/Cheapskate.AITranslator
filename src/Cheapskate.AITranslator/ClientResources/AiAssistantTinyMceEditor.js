define([
    "dojo/_base/declare",
    "epi-addon-tinymce/Editor",
    "cheapskate/AiAssistantClient"
], function (declare, TinyMceEditor, assistantClient) {
    function normalizeContentLink(context) {
        return assistantClient.getContentLink(context);
    }

    return declare("cheapskate/AiAssistantTinyMceEditor", [TinyMceEditor], {
        onTinyMCEInitialized: function () {
            this.inherited(arguments);
            try {
                this._addAssistantControl();
            } catch (error) {
                console.error("Cheapskate Writing Assistant setup failed for TinyMCE.", error);
            }
        },

        contextChanged: function (context, callerData) {
            this.inherited(arguments);
            this._assistantContentLink = normalizeContentLink(context);
        },

        _addAssistantControl: function () {
            var widget = this;
            if (!widget.editor || widget.readOnly || widget._destroyed || widget._assistantButtonHost) {
                return;
            }

            widget.getCurrentContent().then(function (context) {
                widget._assistantContentLink = normalizeContentLink(context);
                return assistantClient.getAvailability();
            }).then(function (availability) {
                if (availability.enabled) {
                    try {
                        widget._renderAssistantControl();
                    } catch (error) {
                        console.error("Cheapskate Writing Assistant could not attach to TinyMCE.", error);
                    }
                }
            }, function (error) {
                console.error("Cheapskate Writing Assistant could not load TinyMCE editor context.", error);
                if (widget._assistantContentLink && !widget._destroyed) {
                    widget._renderAssistantControl();
                }
            });
        },

        _renderAssistantControl: function () {
            var widget = this;
            if (!widget.domNode || !widget.editor || widget._destroyed || widget._assistantButtonHost) {
                return;
            }

            var host = document.createElement("div");
            host.className = "cheapskate-ai-assistant-richtext-actions";

            var button = document.createElement("button");
            assistantClient.attachTinyMceButton(button, widget.editor, function () {
                if (widget._assistantContentLink) {
                    return widget._assistantContentLink;
                }
                return widget.getCurrentContent().then(normalizeContentLink);
            });

            host.appendChild(button);
            var editorContainer = widget.editor.getContainer();
            if (!editorContainer) {
                return;
            }
            var editorArea = editorContainer.querySelector(".tox-edit-area");
            if (!editorArea) {
                console.error("Cheapskate Writing Assistant could not locate the TinyMCE editing area.");
                return;
            }
            widget.domNode.classList.add("cheapskate-ai-assistant-richtext-editor");
            widget._assistantButtonHost = host;
            editorArea.appendChild(host);
        },

        destroy: function () {
            if (this._assistantButtonHost && this._assistantButtonHost.parentNode) {
                this._assistantButtonHost.parentNode.removeChild(this._assistantButtonHost);
            }
            this._assistantButtonHost = null;
            this.inherited(arguments);
        }
    });
});
