using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>Replaces AutoMapper with the drop-in, which keeps the namespaces and type names.</summary>
internal sealed class AutoMapperMove : ILibraryMove
{
    private const string Library = "AutoMapper";
    private static readonly HashSet<string> Ids = new(StringComparer.OrdinalIgnoreCase)
    {
        "AutoMapper",
        "AutoMapper.Extensions.Microsoft.DependencyInjection",
    };

    public string Name => "automapper";

    public async Task PlanAsync(MoveContext context)
    {
        var workspace = context.Workspace;
        var report = context.Report;
        var target = new PackageTarget(Destinations.DropInPackage, context.Options.PackageVersion ?? Destinations.DefaultDropInVersion);
        var map = new PackageMap(Library, Ids.Select(id => KeyValuePair.Create(id, target)));

        foreach (var file in workspace.Files.Where(f => f.Error is not null && f.Text.Contains(Library, StringComparison.OrdinalIgnoreCase)))
            report.Add(Library, FindingKind.Refused, workspace.Relative(file.Path), $"the file is not readable as XML ({file.Error}), so its references were not changed");

        var direct = PackageUse.Direct(workspace, Ids);
        if (direct.Count == 0 && !workspace.Files.Any(f => f.PackageItems().Any(i => i.Names(Ids))))
            return;

        var foreign = await ForeignPackages.FindAsync(context, Ids, id => id.Contains(Library, StringComparison.OrdinalIgnoreCase));
        var users = direct.Union(foreign.Keys).ToHashSet();
        var moving = new HashSet<Project>();
        foreach (var group in ProjectGroups.Build(workspace, users, Ids))
        {
            if (!group.Any(workspace.Selected.Contains))
                continue;
            if (!group.Any(direct.Contains))
            {
                foreach (var project in group)
                    report.Add(Library, FindingKind.LeftAlone, project.Name, $"uses AutoMapper only through another package. {foreign[project]}");
                continue;
            }
            var reasons = group.SelectMany(p => Blockers(context, p, foreign).Select(r => (Project: p, Reason: r))).ToList();
            if (reasons.Count == 0)
            {
                moving.UnionWith(group);
                continue;
            }
            foreach (var (project, reason) in reasons)
                report.Add(Library, FindingKind.Refused, project.Name, reason);
            foreach (var project in group.Where(p => reasons.All(r => r.Project != p)))
                report.Add(Library, FindingKind.Refused, project.Name, $"shares AutoMapper types with {reasons[0].Project.Name}, which cannot move, so it stays too");
        }

        foreach (var project in moving.Where(p => !workspace.Selected.Contains(p)))
            report.Add(Library, FindingKind.Note, project.Name, "was not asked for, and moved because it shares AutoMapper types or a version file with a project that was");
        new ReferenceMove(workspace, map, report).Apply(moving, users.Except(moving).ToHashSet());
        AssemblyNameStrings.Rewrite(context, moving);
    }

    private static IEnumerable<string> Blockers(MoveContext context, Project project, Dictionary<Project, string> foreign)
    {
        if (PackageUse.LegacyReference(project, Ids) is { } legacy)
            yield return legacy;
        if (foreign.TryGetValue(project, out var reason))
            yield return reason;

        foreach (var item in PackageUse.References(project, Ids))
        {
            if (item.Ids.Any(id => !Ids.Contains(id)) && (item.RawVersion ?? item.RawVersionOverride) is not null)
                yield return $"{string.Join(";", item.Ids)} share one version in one item. Give each package its own PackageReference first.";
            var id = item.Ids.First(Ids.Contains);
            var versions = PackageUse.Versions(context.Workspace, project, item, id);
            if (versions.Count == 0)
            {
                yield return $"the version of {id} was not found in the project, in a central file or in a property, so the new version cannot be put in its place";
                continue;
            }
            // The two package ids are versioned apart, and only AutoMapper's own number says which API the code uses.
            var lowest = versions.Select(PackageVersionNumber.Lowest).OfType<Version>().Order().FirstOrDefault();
            if (id.Equals(Library, StringComparison.OrdinalIgnoreCase) && lowest is { Major: < 9 })
            {
                foreach (var use in RemovedApi.Before9(context, project))
                    yield return use;
            }
        }
    }
}
