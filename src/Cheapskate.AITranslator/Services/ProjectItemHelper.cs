using EPiServer.Core;
using EPiServer.DataAbstraction;

namespace Cheapskate.AITranslator.Services;

internal static class ProjectItemHelper
{
    public static void SaveDraft(ProjectRepository projectRepository, int projectId, IContent content)
    {
        var language = (content as ILocalizable)?.Language.Name;
        var existingItem = projectRepository
            .GetItems([content.ContentLink.ToReferenceWithoutVersion()])
            .FirstOrDefault(item =>
                item.ProjectID == projectId
                && string.Equals(item.Language.Name, language, StringComparison.OrdinalIgnoreCase));

        if (existingItem == null)
        {
            projectRepository.SaveItems([new ProjectItem(projectId, content)]);
            return;
        }

        var updatedItem = existingItem.CreateWritableClone();
        updatedItem.ContentLink = content.ContentLink;
        projectRepository.SaveItems([updatedItem]);
    }
}
