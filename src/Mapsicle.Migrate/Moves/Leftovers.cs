using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <param name="HasToMove">Whether a package of the library at this version is one the command replaces.</param>
internal sealed record WatchedLibrary(string Library, IReadOnlySet<string> Ids, Func<string, Version?, bool> HasToMove);

/// <summary>
/// Finds the projects that still get a replaced library once the move is done. The command reported
/// success on a codebase whose test projects got AutoMapper from a framework package, so the old
/// library was still there and still loaded.
/// </summary>
internal static class Leftovers
{
    /// <summary>
    /// Works out what will be left from the last restore, without the references that move. A project
    /// whose restore is missing or older than its files is judged by <paramref name="foreign"/>.
    /// </summary>
    public static async Task PlanAsync(MoveContext context, WatchedLibrary library, IReadOnlyDictionary<Project, ForeignPackage> foreign, IReadOnlySet<Project> moved)
    {
        context.Watched.Add(library);
        var byPath = context.Workspace.Projects.ToDictionary(p => p.Path, Workspace.PathComparer);
        bool Drops(Project project, string id) => library.Ids.Contains(id) && moved.Contains(project);

        var chains = new List<(Project Project, ResolvedGraph.Chain Chain)>();
        foreach (var project in context.Workspace.Selected)
        {
            if (project.Resolved is { } graph && project.IsRestoredSinceItsFilesChanged)
                chains.AddRange(Find(library, graph, (path, id) => (path is null ? project : byPath.GetValueOrDefault(path)) is { } owner && Drops(owner, id), asAsked: true).Select(c => (project, c)));
            else if (foreign.TryGetValue(project, out var package) && library.HasToMove(package.Brings, package.Version) && !IsRefused(context.Report, library, project))
                context.Report.Add(library.Library, FindingKind.Refused, project.Name, $"still gets {library.Library} after the move. {package.Reason}");
        }
        await ReportAsync(context, library, byPath, chains);
    }

    /// <summary>Reads what the restores after the move resolved. It sees what the plan could not, such as a reference in a file outside the codebase.</summary>
    public static async Task CheckAsync(MoveContext context, Workspace restored)
    {
        var byPath = restored.Projects.ToDictionary(p => p.Path, Workspace.PathComparer);
        foreach (var library in context.Watched)
        {
            var chains = restored.Selected.Where(p => p.Resolved is not null && p.IsRestoredSinceItsFilesChanged)
                .SelectMany(p => Find(library, p.Resolved!, (_, _) => false, asAsked: false).Select(c => (p, c))).ToList();
            await ReportAsync(context, library, byPath, chains);
        }
    }

    private static IReadOnlyList<ResolvedGraph.Chain> Find(WatchedLibrary library, ResolvedGraph graph, Func<string?, string, bool> drops, bool asAsked)
        => graph.ChainsTo(l => library.Ids.Contains(l.Id) && library.HasToMove(l.Id, PackageVersionNumber.Lowest(l.Version)), drops, asAsked);

    /// <summary>One refusal for each project that brings the library in, naming the projects that get it from there.</summary>
    private static async Task ReportAsync(MoveContext context, WatchedLibrary library, Dictionary<string, Project> byPath, List<(Project Project, ResolvedGraph.Chain Chain)> chains)
    {
        foreach (var group in chains.GroupBy(c => c.Chain.Owner is { } path && byPath.TryGetValue(path, out var owner) ? owner : c.Project))
        {
            if (IsRefused(context.Report, library, group.Key))
                continue;
            var reasons = new List<string>();
            foreach (var (_, chain) in group.DistinctBy(c => string.Join('>', c.Chain.Packages)))
            {
                var found = $"{chain.Packages[^1]} {chain.Version}";
                if (chain.Packages.Count == 1)
                    reasons.Add($"{found} is a reference of its own, in a file this tool did not read or could not change.");
                else
                    reasons.Add($"{chain.Packages[0]} brings {found} ({string.Join(" -> ", chain.Packages)}). {await ForeignPackages.WayOutAsync(context, chain.Packages[0], library.Ids, library.HasToMove)}");
            }
            var others = group.Select(c => c.Project).Where(p => p != group.Key).Select(p => p.Name).Distinct().Order(StringComparer.Ordinal).ToList();
            var also = others.Count == 0 ? "" : $" {string.Join(", ", others)} {(others.Count == 1 ? "gets" : "get")} it from this project.";
            context.Report.Add(library.Library, FindingKind.Refused, group.Key.Name, $"still gets {library.Library} after the move. {string.Join(" ", reasons)}{also}");
        }
    }

    private static bool IsRefused(MigrationReport report, WatchedLibrary library, Project project)
        => report.Findings.Any(f => f.Kind == FindingKind.Refused && f.Library == library.Library && f.Where == project.Name);
}
