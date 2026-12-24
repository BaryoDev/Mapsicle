using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// The steps every library shares: find who uses it, keep together the projects that share its
/// types, refuse the groups with an obstacle, and rewrite the rest.
/// </summary>
internal abstract class LibraryMove : ILibraryMove
{
    public abstract string Name { get; }

    /// <summary>The library's name as the report writes it.</summary>
    protected abstract string Library { get; }

    protected abstract PackageMap CreateMap(MoveContext context);

    /// <summary>Why a reference on this version stays, or null when it has to move.</summary>
    protected abstract string? LeftAlone(string id, Version? version);

    /// <summary>Whether a third-party package's own dependency on the library stands in the way.</summary>
    protected virtual bool Obstructs(string id, Version? minimum) => true;

    /// <summary>Packages that carry the library's name and are known to bring nothing of it in.</summary>
    protected virtual IReadOnlySet<string> Harmless => new HashSet<string>();

    /// <summary>
    /// Whether a reference that names no version anywhere may move. NuGet resolves one to whatever the
    /// rest of the graph asks for, so the version is only known after a restore.
    /// </summary>
    protected virtual bool MovesWithoutVersion => false;

    /// <summary>
    /// What in the code stands in the way. Asked for the projects that name the library and for the ones
    /// that only reach it through a project reference, as a test project often does.
    /// </summary>
    protected virtual IEnumerable<string> Blockers(MoveContext context, Project project) => [];

    /// <summary>Rewrites the code of every project that reaches the library, its own reference or not.</summary>
    protected virtual void MoveSources(MoveContext context, IReadOnlySet<Project> projects)
    {
    }

    public async Task PlanAsync(MoveContext context)
    {
        var workspace = context.Workspace;
        var report = context.Report;
        var map = CreateMap(context);

        foreach (var file in workspace.Files.Where(f => f.Error is not null && f.Text.Contains(Library, StringComparison.OrdinalIgnoreCase)))
            report.Add(Library, FindingKind.Refused, workspace.Relative(file.Path), $"the file is not readable as XML ({file.Error}), so its references were not changed");

        var direct = PackageUse.Direct(workspace, map.Ids);
        var foreign = await ForeignPackages.FindAsync(context, map.Ids, Obstructs, id => id.Contains(Library, StringComparison.OrdinalIgnoreCase), Harmless);
        bool HasToMove(string id, Version? version) => Obstructs(id, version) && LeftAlone(id, version) is null;
        var users = direct.Union(foreign.Keys).ToHashSet();
        var closures = workspace.Projects.ToDictionary(p => p, p => p.Closure());
        IEnumerable<Project> Reaching(IReadOnlySet<Project> projects) => workspace.Projects.Where(p => closures[p].Overlaps(projects));
        var moving = new HashSet<Project>();
        foreach (var group in ProjectGroups.Build(workspace, users, map.Ids))
        {
            if (!group.Any(workspace.Selected.Contains))
                continue;
            if (!group.Any(direct.Contains))
            {
                foreach (var project in group.Where(p => !HasToMove(foreign[p].Brings, foreign[p].Version)))
                    report.Add(Library, FindingKind.LeftAlone, project.Name, $"uses {Library} only through another package, and {LeftAlone(foreign[project].Brings, foreign[project].Version)}");
                continue;
            }
            var due = Due(context, group, map);
            if (due.Count == 0)
                continue;
            var reasons = group.SelectMany(p => ReferenceBlockers(context, p, map, foreign).Select(r => (Project: p, Reason: r)))
                .Concat(Reaching(group).SelectMany(p => Blockers(context, p).Select(r => (Project: p, Reason: r)))).ToList();
            if (reasons.Count == 0)
            {
                moving.UnionWith(group.Where(p => !map.KeepsIds || due.Contains(p)));
                continue;
            }
            foreach (var (project, reason) in reasons)
                report.Add(Library, FindingKind.Refused, project.Name, reason);
            foreach (var project in group.Where(p => reasons.All(r => r.Project != p)))
                report.Add(Library, FindingKind.Refused, project.Name, $"shares {Library} types with {reasons[0].Project.Name}, which cannot move, so it stays too");
        }

        foreach (var project in moving.Where(p => !workspace.Selected.Contains(p)))
            report.Add(Library, FindingKind.Note, project.Name, $"was not asked for, and moved because it shares {Library} types or a version file with a project that was");
        foreach (var project in moving)
        {
            foreach (var item in PackageUse.References(project, map.Ids))
            {
                foreach (var id in item.Ids.Where(map.Ids.Contains))
                {
                    var versions = PackageUse.Versions(workspace, project, item, id).DefaultIfEmpty("").Where(v => map.Applies(PackageVersionNumber.Lowest(v)));
                    context.Replacements.AddRange(versions.Select(v => new Replacement(Library, map.Ids, project, id, v, map[id])));
                }
            }
        }
        new ReferenceMove(workspace, map, report).Apply(moving, users.Except(moving).ToHashSet());
        if (moving.Count > 0)
            MoveSources(context, Reaching(moving).ToHashSet());
        await Leftovers.PlanAsync(context, new WatchedLibrary(Library, map.Ids, HasToMove), foreign, moving);
    }

    /// <summary>The projects of a group on a version that has to move. The rest are reported with the reason they stay.</summary>
    private HashSet<Project> Due(MoveContext context, IReadOnlySet<Project> group, PackageMap map)
    {
        var due = new HashSet<Project>();
        foreach (var project in group)
        {
            if (PackageUse.LegacyReference(project, map.Ids) is not null)
                due.Add(project);
            foreach (var item in PackageUse.References(project, map.Ids))
            {
                foreach (var id in item.Ids.Where(map.Ids.Contains))
                {
                    var versions = PackageUse.Versions(context.Workspace, project, item, id);
                    var parsed = versions.Select(PackageVersionNumber.Lowest).DefaultIfEmpty(null).ToList();
                    if (parsed.Any(v => LeftAlone(id, v) is null))
                        due.Add(project);
                    else
                        context.Report.Add(Library, FindingKind.LeftAlone, project.Name, $"{id} {string.Join(", ", versions)}: {LeftAlone(id, parsed[0])}");
                }
            }
        }
        return due;
    }

    private IEnumerable<string> ReferenceBlockers(MoveContext context, Project project, PackageMap map, Dictionary<Project, ForeignPackage> foreign)
    {
        if (PackageUse.LegacyReference(project, map.Ids) is { } legacy)
            yield return legacy;
        if (foreign.TryGetValue(project, out var package))
            yield return package.Reason;
        foreach (var item in PackageUse.References(project, map.Ids))
        {
            if (item.Ids.Any(id => !map.Ids.Contains(id)) && (item.RawVersion ?? item.RawVersionOverride) is not null)
                yield return $"{string.Join(";", item.Ids)} share one version in one item. Give each package its own PackageReference first.";
            foreach (var id in item.Ids.Where(map.Ids.Contains))
            {
                if (PackageUse.Versions(context.Workspace, project, item, id).Count == 0 && !(MovesWithoutVersion && !PackageUse.IsCentrallyManaged(project)))
                    yield return $"the version of {id} was not found in the project, in a central file or in a property, so the new version cannot be put in its place";
            }
        }
    }

    /// <summary>The versions of one package a project asks for, lowest first. More than one when they depend on a condition.</summary>
    protected static IReadOnlyList<Version> VersionsOf(MoveContext context, Project project, string id)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { id };
        return PackageUse.References(project, ids)
            .SelectMany(item => PackageUse.Versions(context.Workspace, project, item, id))
            .Select(PackageVersionNumber.Lowest).OfType<Version>().Order().ToList();
    }

    /// <summary>One sentence from a list of places in the code, cut off before it fills the screen.</summary>
    protected static string Sites(IReadOnlyList<string> sites, int limit = 200)
        => string.Join("; ", sites.Take(limit)) + (sites.Count > limit ? $"; and {sites.Count - limit} more" : "");
}
