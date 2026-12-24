using Mapsicle.Migrate.Projects;

namespace Mapsicle.Migrate.Moves;

/// <summary>How one project comes to use a package: where the reference is and which version it asks for.</summary>
internal static class PackageUse
{
    /// <summary>The projects that name one of the packages themselves or through a shared file.</summary>
    public static IReadOnlySet<Project> Direct(Workspace workspace, IReadOnlySet<string> ids)
        => workspace.Projects.Where(p => References(p, ids).Any() || LegacyReference(p, ids) is not null).ToHashSet();

    public static IEnumerable<PackageItem> References(Project project, IReadOnlySet<string> ids)
        => project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include" && i.Names(ids));

    /// <summary>
    /// The versions a reference may resolve to, found the way NuGet would: on the item, on an Update
    /// item, or in a central file. Empty when none of the files in reach gives one.
    /// </summary>
    public static IReadOnlyList<string> Versions(Workspace workspace, Project project, PackageItem reference, string id)
    {
        if ((reference.RawVersionOverride ?? reference.RawVersion) is { } own)
            return workspace.Properties.Expand(own);
        return project.PackageItems()
            .Where(i => i != reference && i.Ids.Contains(id, StringComparer.OrdinalIgnoreCase))
            .Where(i => i.Kind == PackageItemKind.CentralVersion || i.Operation == "update")
            .Select(i => i.RawVersionOverride ?? i.RawVersion)
            .OfType<string>()
            .SelectMany(v => workspace.Properties.Expand(v))
            .Distinct()
            .ToList();
    }

    public static bool IsCentrallyManaged(Project project)
        => project.Files.SelectMany(f => f.Elements("ManagePackageVersionsCentrally").Select(e => e.InnerText(f.Text)))
            .Any(v => v.Equals("true", StringComparison.OrdinalIgnoreCase))
            || project.PackageItems().Any(i => i.Kind == PackageItemKind.CentralVersion);

    /// <summary>Why a project's reference is in a form this tool does not rewrite, or null.</summary>
    public static string? LegacyReference(Project project, IReadOnlySet<string> ids)
    {
        if (project.HasPackagesConfig)
        {
            var text = File.ReadAllText(Path.Combine(project.File.Directory, "packages.config"));
            foreach (var id in ids)
            {
                if (text.Contains($"id=\"{id}\"", StringComparison.OrdinalIgnoreCase))
                    return $"{id} comes from packages.config. Convert the project to PackageReference first, then run this again.";
            }
        }
        foreach (var file in project.Files)
        {
            foreach (var reference in file.Elements("Reference"))
            {
                var name = reference.Attribute("Include")?.Value.Split(',')[0].Trim();
                if (name is not null && ids.Contains(name))
                    return $"{name} is referenced as an assembly file, not as a package. Replace the <Reference> with a PackageReference first, then run this again.";
            }
        }
        return null;
    }
}
