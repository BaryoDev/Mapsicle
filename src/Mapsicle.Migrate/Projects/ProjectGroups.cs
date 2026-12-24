namespace Mapsicle.Migrate.Projects;

/// <summary>
/// Splits the projects that use a package into groups that have to move together. Two of them are
/// joined when one project sees both, because that project would otherwise get the same types from
/// two assemblies, or when both receive the reference from one shared file.
/// </summary>
internal static class ProjectGroups
{
    public static IReadOnlyList<IReadOnlySet<Project>> Build(Workspace workspace, IReadOnlySet<Project> users, IReadOnlySet<string> ids)
    {
        var parent = users.ToDictionary(p => p, p => p);
        foreach (var project in workspace.Projects)
            Join(project.Closure().Where(users.Contains));
        foreach (var file in workspace.Files.Where(f => !f.IsProject && f.PackageItems().Any(i => i.Kind != PackageItemKind.CentralVersion && i.Names(ids))))
            Join(users.Where(p => p.Files.Contains(file)));
        return users.GroupBy(Find).Select(g => (IReadOnlySet<Project>)g.ToHashSet()).ToList();

        void Join(IEnumerable<Project> projects)
        {
            Project? first = null;
            foreach (var project in projects)
            {
                if (first is null)
                    first = project;
                else
                    parent[Find(project)] = Find(first);
            }
        }

        Project Find(Project project)
        {
            while (parent[project] != project)
                project = parent[project] = parent[parent[project]];
            return project;
        }
    }
}
