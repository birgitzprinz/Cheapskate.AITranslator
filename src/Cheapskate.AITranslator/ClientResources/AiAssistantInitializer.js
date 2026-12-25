define([
    "dojo/_base/declare",
    "dijit/_WidgetBase",
    "epi-cms/_ContentContextMixin",
    "cheapskate/AiAssistantClient"
], function (declare, _WidgetBase, _ContentContextMixin, assistantClient) {
    function normalizeContentLink(context) {
        var link = assistantClient.getContentLink
            ? assistantClient.getContentLink(context)
            : context && (context.contentLink || context.ContentLink);
        return link == null ? "" : String(link);
    }

    return declare([_WidgetBase, _ContentContextMixin], {
        postCreate: function () {
            this.inherited(arguments);
            var self = this;
            this._contextGeneration = 0;
            var generation = this._contextGeneration;
            window.cheapskateAiAssistantContentLinkPromise = this.getCurrentContent().then(function (context) {
                if (generation === self._contextGeneration) {
                    self._setContentLink(context);
                }
                return normalizeContentLink(context);
            }, function (error) {
                console.error("Cheapskate Writing Assistant could not resolve the current CMS content.", error);
                return "";
            });
        },

        contextChanged: function (context, callerData) {
            this.inherited(arguments);
            this._contextGeneration++;
            this._setContentLink(context);
        },

        _setContentLink: function (context) {
            window.cheapskateAiAssistantContentLink = normalizeContentLink(context);
            window.cheapskateAiAssistantContentLinkPromise = Promise.resolve(window.cheapskateAiAssistantContentLink);
        }
    });
});
