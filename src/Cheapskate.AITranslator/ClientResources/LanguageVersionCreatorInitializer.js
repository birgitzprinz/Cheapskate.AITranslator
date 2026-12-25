define([
    "dojo/_base/declare",
    "xstyle/css!cheapskate/LanguageVersionCreator.css",
    "epi/_Module",
    "epi/dependency",
    "cheapskate/commands/LanguageVersionCreatorToolbarProvider",
    "cheapskate/AiAssistantInitializer"
], function (
    declare,
    css,
    _Module,
    dependency,
    LanguageVersionCreatorToolbarProvider,
    AiAssistantInitializer
) {
    return declare([_Module], {
        initialize: function () {
            this.inherited(arguments);

            var commandregistry = dependency.resolve("epi.globalcommandregistry");
            if (commandregistry && commandregistry.registerProvider) {
                commandregistry.registerProvider("epi.cms.globalToolbar", new LanguageVersionCreatorToolbarProvider());
            }

            this.aiAssistantInitializer = new AiAssistantInitializer();
            this.aiAssistantInitializer.startup();
        }
    });
});
