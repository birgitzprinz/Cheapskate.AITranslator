define([
    "cheapskate/AiAssistantClient"
], function (assistantClient) {
    function normalizeContentLink(context) {
        return assistantClient.getContentLink(context);
    }

    function getEditorNode(widget) {
        var node = widget.focusNode || widget.textbox;
        if (node && node.matches && node.matches("input[type='text'], textarea")) {
            return node;
        }

        if (!widget.domNode) {
            return null;
        }
        if (widget.domNode.matches && widget.domNode.matches("input[type='text'], textarea")) {
            return widget.domNode;
        }
        return widget.domNode.querySelector
            ? widget.domNode.querySelector("input[type='text'], textarea")
            : null;
    }

    function getEditorHost(widget, node) {
        var fieldContainer = node && node.parentElement;
        var widgetNode = widget.domNode;
        if (widgetNode === node) {
            return fieldContainer;
        }
        if (widgetNode
            && widgetNode !== node
            && typeof widgetNode.contains === "function"
            && widgetNode.contains(fieldContainer)) {
            return widgetNode;
        }
        return fieldContainer && fieldContainer.parentElement
            ? fieldContainer.parentElement
            : fieldContainer;
    }

    return function (format) {
        return {
            postCreate: function () {
                this.inherited(arguments);
                this._assistantContentLink = "";
                try {
                    this._addAssistantControl();
                } catch (error) {
                    console.error("Cheapskate AI Assistant editor setup failed.", error);
                }
            },

            contextChanged: function (context, callerData) {
                this.inherited(arguments);
                this._assistantContentLink = normalizeContentLink(context);
            },

            _addAssistantControl: function () {
                var widget = this;
                var node = getEditorNode(widget);
                if (!node || node.disabled || node.readOnly || widget.disabled || widget.readOnly) {
                    return;
                }

                widget.getCurrentContent().then(function (context) {
                    widget._assistantContentLink = normalizeContentLink(context);
                    return assistantClient.getAvailability();
                }).then(function (availability) {
                    if (availability.enabled) {
                        widget._renderAssistantControl();
                    }
                }, function (error) {
                    console.error("Cheapskate AI Assistant could not load editor context or availability.", error);
                    if (widget._assistantContentLink && !widget._destroyed) {
                        widget._renderAssistantControl();
                    }
                });
            },

            _renderAssistantControl: function () {
                var widget = this;
                var node = getEditorNode(widget);
                var fieldContainer = node && node.parentElement;
                var host = getEditorHost(widget, node);
                if (!host
                    || node.disabled
                    || node.readOnly
                    || widget.disabled
                    || widget.readOnly
                    || widget._destroyed
                    || widget._assistantButton) {
                    return;
                }

                if (window.getComputedStyle(host).position === "static") {
                    host.style.position = "relative";
                }
                var isTextarea = node.tagName === "TEXTAREA";
                var isTextareaRoot = isTextarea && widget.domNode === node;
                if (isTextareaRoot) {
                    node.style.boxSizing = "border-box";
                    node.style.paddingBottom = "34px";
                } else if (fieldContainer) {
                    fieldContainer.style.boxSizing = "border-box";
                    if (isTextarea) {
                        fieldContainer.style.paddingBottom = "34px";
                    } else {
                        fieldContainer.style.paddingRight = "38px";
                    }
                }

                var button = document.createElement("button");
                assistantClient.attachButton(button, {
                    format: format,
                    getValue: function () { return widget.get("value") || ""; },
                    setValue: function (value) {
                        widget.set("value", value, false);
                        if (typeof widget.validate === "function") {
                            widget.validate();
                        }
                    },
                    focus: function () {
                        if (typeof widget.onFocus === "function") {
                            widget.onFocus();
                        }
                    },
                    onChange: function (value) {
                        if (typeof widget.onChange === "function") {
                            widget.onChange(value);
                        }
                    }
                }, function () {
                    if (widget._assistantContentLink) {
                        return widget._assistantContentLink;
                    }
                    return widget.getCurrentContent
                        ? widget.getCurrentContent().then(normalizeContentLink)
                        : "";
                });
                if (isTextareaRoot) {
                    button.style.right = "auto";
                    button.style.bottom = "auto";
                } else {
                    button.style.right = "3px";
                    button.style.top = isTextarea ? "auto" : "50%";
                    button.style.bottom = isTextarea ? "3px" : "auto";
                }
                if (!isTextarea) {
                    button.style.transform = "translateY(-50%)";
                }
                widget._assistantButton = button;
                host.appendChild(button);

                if (isTextareaRoot) {
                    var updateButtonPosition = function () {
                        if (widget._destroyed || !button.isConnected) {
                            return;
                        }
                        var nodeRect = node.getBoundingClientRect();
                        var hostRect = host.getBoundingClientRect();
                        var buttonRect = button.getBoundingClientRect();
                        button.style.left = (nodeRect.right - hostRect.left - buttonRect.width - 3) + "px";
                        button.style.top = (nodeRect.bottom - hostRect.top - buttonRect.height - 3) + "px";
                    };
                    updateButtonPosition();
                    if (typeof window.ResizeObserver === "function") {
                        widget._assistantButtonPositionObserver = new window.ResizeObserver(updateButtonPosition);
                        widget._assistantButtonPositionObserver.observe(node);
                    } else {
                        widget._assistantButtonPositionHandler = updateButtonPosition;
                        widget._assistantButtonPositionNode = node;
                        node.addEventListener("input", updateButtonPosition);
                    }
                }
            },

            destroy: function () {
                if (this._assistantButtonPositionObserver) {
                    this._assistantButtonPositionObserver.disconnect();
                    this._assistantButtonPositionObserver = null;
                }
                if (this._assistantButtonPositionHandler && this._assistantButtonPositionNode) {
                    this._assistantButtonPositionNode.removeEventListener("input", this._assistantButtonPositionHandler);
                    this._assistantButtonPositionHandler = null;
                    this._assistantButtonPositionNode = null;
                }
                if (this._assistantButton && this._assistantButton.parentNode) {
                    this._assistantButton.parentNode.removeChild(this._assistantButton);
                }
                this.inherited(arguments);
            }
        };
    };
});
