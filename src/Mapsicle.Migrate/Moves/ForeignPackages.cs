using Mapsicle.Migrate.Projects;

namespace Mapsicle.Migrate.Moves;

/// <summary>A third-party package that brings a replaced library in.</summary>
/// <param name="Reason">What the report says about it.</param>
/// <param name="Brings">The package of the library that it depends on.</param>
/// <param name="Version">The lowest version of that package it accepts, or null when that is not known.</param>
internal sealed record ForeignPackage(string Reason, string Brings, Version? Version);

/// <summary>
/// Finds third-party packages that bring the old library in on their own. Moving a project that has
/// one would load the old types and the new types side by side.
/// </summary>
internal static class ForeignPackages
{
    /// <summary>The other libraries the command moves. None of them depends on another one, so their dependencies are not asked for.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) { MediatRMove.Package, "MassTransit", FluentAssertionsMove.Package, FluentAssertionsMove.FreePackage, EpplusMove.Package };

    private const string Guide = "https://github.com/BaryoDev/Mapsicle/blob/main/docs/migrating-from-automapper.md#two-packages-to-replace-by-hand";

    /// <summary>What the guide replaces in each package that the drop-in leaves out for the dependency it needs.</summary>
    private static readonly Dictionary<string, string> ByHand = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AutoMapper.Contrib.Autofac.DependencyInjection"] = "RegisterAutoMapper with a few lines that register the profiles and the mapper with Autofac",
        ["AutoMapper.Collection.EntityFrameworkCore"] = "UseEntityFrameworkCoreModel with EqualityComparison, and Persist with a query",
    };

    public static async Task<Dictionary<Project, ForeignPackage>> FindAsync(MoveContext context, IReadOnlySet<string> ids, Func<string, Version?, bool> obstructs, Func<string, bool> suspicious, IReadOnlySet<string> harmless)
    {
        var found = new Dictionary<Project, ForeignPackage>();
        var answers = new Dictionary<(string, string), Task<DependenceAnswer>>();
        foreach (var project in context.Workspace.Projects)
        {
            // What a restore resolved is exact, so nothing has to be guessed or downloaded.
            if (PackageGraph.FromAssets(project, ids, obstructs) is { } resolved)
            {
                if (resolved.Count > 0)
                    found[project] = new(await ReasonAsync(resolved[0].Id, $"{resolved[0].Id} -> {resolved[0].DependsOn}"), resolved[0].DependsOn, resolved[0].Version);
                continue;
            }
            foreach (var item in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include"))
            {
                foreach (var id in item.Ids.Where(i => !ids.Contains(i) && !harmless.Contains(i) && !Known.Contains(i) && !PackageGraph.Skipped(i) && !i.Equals(Destinations.DropInPackage, StringComparison.OrdinalIgnoreCase)))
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
                        found.TryAdd(project, new(await ReasonAsync(id, answer.Through!), answer.Found!, answer.Version));
                    else if (answer.Result == Dependence.Unknown && suspicious(id))
                        found.TryAdd(project, new($"{id} looks like an extension of it and its dependencies could not be read, so whether it brings the old package back is not known. Restore the project or name a feed that has it with --source, then run this again.", ids.First(), null));
                    else if (answer.Result == Dependence.Unknown)
                        context.Report.Add("packages", Reporting.FindingKind.Note, project.Name, $"the dependencies of {id} {version} could not all be read, so a package that brings an old library back would not have been noticed");
                }
            }
        }
        return found;

        async Task<string> ReasonAsync(string id, string path)
            => $"{id} depends on it ({path}), so the old package would come back beside the new one. {await WayOutAsync(context, id, ids, obstructs)}";
    }

    public static async Task<string> WayOutAsync(MoveContext context, string id, IReadOnlySet<string> ids, Func<string, Version?, bool> counts)
        => await context.Packages.NewestWithoutAsync(id, ids, counts) is { } newest
            ? $"{id} {newest} no longer needs it, so upgrade {id} first."
            : $"Replace or remove {id} first.{(ByHand.TryGetValue(id, out var lines) ? $" By hand: {Guide} replaces {lines}." : "")}";
}
