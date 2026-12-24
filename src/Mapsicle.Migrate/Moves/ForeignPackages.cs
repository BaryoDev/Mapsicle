using Mapsicle.Migrate.Projects;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Finds third-party packages that bring the old library in on their own. Moving a project that has
/// one would load the old types and the new types side by side.
/// </summary>
internal static class ForeignPackages
{
    public static async Task<Dictionary<Project, string>> FindAsync(MoveContext context, IReadOnlySet<string> ids, Func<string, Version?, bool> obstructs, Func<string, bool> suspicious, IReadOnlySet<string> harmless)
    {
        var found = new Dictionary<Project, string>();
        var answers = new Dictionary<(string, string), Task<DependenceAnswer>>();
        foreach (var project in context.Workspace.Projects)
        {
            // What a restore resolved is exact, so nothing has to be guessed or downloaded.
            if (PackageGraph.FromAssets(project, ids, obstructs) is { } resolved)
            {
                if (resolved.Count > 0)
                    found[project] = await ReasonAsync(resolved[0].Id, $"{resolved[0].Id} -> {resolved[0].DependsOn}");
                continue;
            }
            foreach (var item in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include"))
            {
                foreach (var id in item.Ids.Where(i => !ids.Contains(i) && !harmless.Contains(i) && !PackageGraph.Skipped(i) && !i.Equals(Destinations.DropInPackage, StringComparison.OrdinalIgnoreCase)))
                {
                    var version = PackageUse.Versions(context.Workspace, project, item, id).FirstOrDefault() ?? "";
                    if (!answers.TryGetValue((id.ToLowerInvariant(), version), out var answer))
                        answers[(id.ToLowerInvariant(), version)] = answer = context.Packages.DependsOnAsync(id, version, ids, obstructs);
                }
            }
        }
        await Task.WhenAll(answers.Values);

        foreach (var project in context.Workspace.Projects.Where(p => !found.ContainsKey(p) && PackageGraph.FromAssets(p, ids, obstructs) is null))
        {
            foreach (var item in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include"))
            {
                foreach (var id in item.Ids)
                {
                    var version = PackageUse.Versions(context.Workspace, project, item, id).FirstOrDefault() ?? "";
                    if (!answers.TryGetValue((id.ToLowerInvariant(), version), out var task))
                        continue;
                    var answer = await task;
                    if (answer.Result == Dependence.Yes)
                        found.TryAdd(project, await ReasonAsync(id, answer.Through!));
                    else if (answer.Result == Dependence.Unknown && suspicious(id))
                        found.TryAdd(project, $"{id} looks like an extension of it and its dependencies could not be read, so whether it brings the old package back is not known. Restore the project or name a feed that has it with --source, then run this again.");
                    else if (answer.Result == Dependence.Unknown)
                        context.Report.Add("packages", Reporting.FindingKind.Note, project.Name, $"the dependencies of {id} {version} could not all be read, so a package that brings an old library back would not have been noticed");
                }
            }
        }
        return found;

        async Task<string> ReasonAsync(string id, string path)
        {
            var newest = await context.Packages.NewestWithoutAsync(id, ids, obstructs);
            var wayOut = newest is null ? $"Replace or remove {id} first." : $"{id} {newest} no longer needs it, so upgrade {id} first.";
            return $"{id} depends on it ({path}), so the old package would come back beside the new one. {wayOut}";
        }
    }
}
