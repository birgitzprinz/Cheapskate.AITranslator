using System.ComponentModel.DataAnnotations;
using EPiServer.Core;
using EPiServer.Shell.ObjectEditing;
using EPiServer.Shell.ObjectEditing.EditorDescriptors;
using EPiServer.Web;
using CmsTextareaEditorDescriptor = EPiServer.Cms.Shell.UI.ObjectEditing.EditorDescriptors.TextareaEditorDescriptor;

namespace Cheapskate.AITranslator.Infrastructure.Episerver;

[EditorDescriptorRegistration(
    TargetType = typeof(string),
    EditorDescriptorBehavior = EditorDescriptorBehavior.OverrideDefault)]
public sealed class AiAssistantStringEditorDescriptor : StringEditorDescriptor
{
    public override void ModifyMetadata(ExtendedMetadata metadata, IEnumerable<Attribute> attributes)
    {
        base.ModifyMetadata(metadata, attributes);
        metadata.ClientEditingClass = "cheapskate/AiAssistantTextEditor";
    }
}

[EditorDescriptorRegistration(
    TargetType = typeof(string),
    UIHint = UIHint.Textarea,
    EditorDescriptorBehavior = EditorDescriptorBehavior.OverrideDefault)]
public sealed class AiAssistantTextareaEditorDescriptor : CmsTextareaEditorDescriptor
{
    public override void ModifyMetadata(ExtendedMetadata metadata, IEnumerable<Attribute> attributes)
    {
        base.ModifyMetadata(metadata, attributes);
        metadata.ClientEditingClass = "cheapskate/AiAssistantTextareaEditor";
    }
}

[EditorDescriptorRegistration(
    TargetType = typeof(XhtmlString),
    EditorDescriptorBehavior = EditorDescriptorBehavior.ExtendBase)]
public sealed class AiAssistantXhtmlStringEditorDescriptor : EditorDescriptor
{
    public override void ModifyMetadata(ExtendedMetadata metadata, IEnumerable<Attribute> attributes)
    {
        base.ModifyMetadata(metadata, attributes);
        metadata.ClientEditingClass = "cheapskate/AiAssistantTinyMceEditor";
    }
}
