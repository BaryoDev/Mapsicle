using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// A replaced package can be the only one that brought another package in. AutoMapper 15 and MediatR 13
/// bring Microsoft.Extensions.Logging, the packages they become do not, and code that used ILogger
/// without a reference of its own stopped compiling. Such a package gets a reference where the code uses
/// its types, on the version that was in use, and also where that cannot be told.
/// </summary>
internal sealed class KeptDependencies
{
    private const string AspNetCore = PackageDependency.FrameworkPrefix + "Microsoft.AspNetCore.App";

    /// <summary>Microsoft.Extensions packages that are not in the ASP.NET Core framework.</summary>
    private static readonly string[] OutsideAspNetCore =
        ["Microsoft.Extensions.DependencyModel", "Microsoft.Extensions.Http.", "Microsoft.Extensions.Caching.StackExchangeRedis", "Microsoft.Extensions.Caching.SqlServer", "Microsoft.Extensions.Caching.Hybrid"];

    /// <summary>Words that need a package at this version or above, when the drop-in alone would bring an older one.</summary>
    private static readonly (string Id, Version Since, string Word) Newer = ("Microsoft.Extensions.DependencyInjection.Abstractions", new Version(8, 0), "Keyed");

    private readonly MoveContext _context;
    private readonly ILookup<Project, Replacement> _replaced;
    private readonly Dictionary<Project, Dictionary<string, string>> _added = [];
    private readonly Dictionary<(MsBuildFile File, string Id), string> _central = [];

    private readonly FrameworkSurface _framework;
    private readonly HashSet<string> _unread = new(StringComparer.OrdinalIgnoreCase);

    private KeptDependencies(MoveContext context)
    {
        _context = context;
        _framework = new FrameworkSurface(context.Packages);
        _replaced = context.Replacements.ToLookup(r => r.Project);
    }

    public static async Task AddAsync(MoveContext context)
    {
        if (context.Replacements.Count == 0)
            return;
        var kept = new KeptDependencies(context);
        // Referenced projects first, since what is added to one reaches the projects above it.
        foreach (var project in context.Workspace.Projects.OrderBy(p => p.Closure().Count))
            await kept.AddAsync(project);
        foreach (var ((file, id), version) in kept._central)
        {
            var (kind, operation) = file.HoldsOlderCentralVersions ? ("PackageReference", "Update") : ("PackageVersion", "Include");
            Insert(file, kind, $"<{kind} {operation}=\"{id}\" Version=\"{version}\" />");
        }
    }

    private async Task AddAsync(Project project)
    {
        var closure = project.Closure();
        var replaced = closure.SelectMany(p => _replaced[p]).ToList();
        if (replaced.Count == 0)
            return;
        var frameworks = TargetFrameworks.Of(_context.Workspace, project);
        var lost = await LostAsync(replaced, frameworks);
        if (lost.Count == 0)
            return;
        var (provided, complete) = await ProvidedAsync(closure, frameworks);
        var gone = lost.Keys.Where(id => !(provided.TryGetValue(id, out var version) && !TooOld(project, id, version))
            && !(provided.ContainsKey(AspNetCore) && InAspNetCore(id))).ToList();
        if (gone.Count == 0)
            return;
        var names = new CodeNames(_context.Sources, project);
        var needs = new Dictionary<string, Need>();
        foreach (var id in gone)
        {
            var need = await NeedAsync(project, names, id, lost[id].Version, frameworks, provided);
            if (need != Need.No)
                needs[id] = need;
        }
        foreach (var id in await OutermostAsync([.. needs.Keys], lost, frameworks))
        {
            var by = lost[id].By;
            var version = VersionOf(project, id, lost[id].Version);
            Reference(project, id, version);
            _added.TryAdd(project, new(StringComparer.OrdinalIgnoreCase));
            _added[project][id] = version;
            var (kind, why) = (needs[id], complete) switch
            {
                (Need.Unknown, _) => (FindingKind.Note, $"because {by.OldId} brought it, and whether the code uses it could not be read. Take it out again if the build does without it"),
                (_, false) => (FindingKind.Note, $"because the code uses it and it came with {by.OldId}. Another package may bring it too, and not all of them could be read"),
                _ => (FindingKind.Moved, $"because the code uses it and only {by.OldId} brought it"),
            };
            _context.Report.Add(by.Library, kind, project.Name, $"{id} {version} is added, {why}");
        }
    }

    private enum Need
    {
        No,
        Yes,
        Unknown,
    }

    private static string VersionOf(Project project, string id, string asked) => PackageGraph.ResolvedVersion(project, id) ?? asked;

    /// <summary>
    /// Compares the names in the package's assemblies with the ones in the code. An import counts when
    /// nothing else in reach has that namespace, because it does not compile without one.
    /// </summary>
    private async Task<Need> NeedAsync(Project project, CodeNames names, string id, string version, IReadOnlyList<string> frameworks, Dictionary<string, string> provided)
    {
        var result = Need.No;
        foreach (var framework in frameworks.Count == 0 ? [null] : frameworks.Select(f => (string?)f))
        {
            if (framework is not null && FrameworkSurface.Holds(framework, id, version))
                continue;
            if (await _context.Packages.SurfaceAsync(id, VersionOf(project, id, version), framework) is not { } surface)
            {
                result = Need.Unknown;
                continue;
            }
            var own = framework is null ? [] : await _framework.OfAsync(framework);
            if (names.Uses(surface, type => own.Any(o => o.Types.Contains(type))))
                return Need.Yes;
            foreach (var space in surface.Namespaces.Where(names.Imported.Contains).Where(n => !own.Any(o => o.Namespaces.Contains(n)) && !names.Declares(n)))
            {
                if (!await IsElsewhereAsync(project, space, provided, framework))
                    return Need.Yes;
            }
        }
        return result;
    }

    private async Task<bool> IsElsewhereAsync(Project project, string space, Dictionary<string, string> provided, string? framework)
    {
        foreach (var reference in project.Closure().Where(p => p != project))
        {
            if (_context.Sources.Mentioning([reference], $"namespace {space}").Any())
                return true;
        }
        var packages = provided.Where(p => p.Value.Length > 0).ToList();
        if (packages.Any(p => p.Key.Equals(space, StringComparison.OrdinalIgnoreCase) || p.Key.Equals(space + ".Abstractions", StringComparison.OrdinalIgnoreCase)))
            return true;
        foreach (var (id, version) in packages)
        {
            if (await _context.Packages.SurfaceAsync(id, VersionOf(project, id, version), framework) is { } surface && surface.Namespaces.Contains(space))
                return true;
        }
        return false;
    }

    /// <summary>What the old packages brought and the new ones do not.</summary>
    private async Task<Dictionary<string, (string Version, Replacement By)>> LostAsync(List<Replacement> replaced, IReadOnlyList<string> frameworks)
    {
        var lost = new Dictionary<string, (string, Replacement)>(StringComparer.OrdinalIgnoreCase);
        foreach (var replacement in replaced)
        {
            // A companion package brings the library itself, which is what is being replaced.
            var (before, read) = await _context.Packages.ClosureAsync(replacement.OldId, replacement.OldVersion, frameworks);
            foreach (var (id, version) in before.Where(p => p.Value.Length > 0 && !replaced.Any(r => r.Family.Contains(p.Key))))
            {
                if (!lost.TryGetValue(id, out var known) || PackageVersionNumber.Lowest(known.Item1) < PackageVersionNumber.Lowest(version))
                    lost[id] = (version, replacement);
            }
            if (!read && _unread.Add($"{replacement.OldId} {replacement.OldVersion}".TrimEnd()))
            {
                _context.Report.Add(replacement.Library, FindingKind.Note, replacement.Project.Name,
                    $"what {replacement.OldId} {replacement.OldVersion} brings with it could not be read in full. If the build now misses a package you never named, that is where it came from. A restore beforehand, or --source, lets the tool see it.");
            }
        }
        foreach (var target in replaced.Select(r => r.New).OfType<PackageTarget>().Distinct())
        {
            foreach (var (id, version) in await BroughtByAsync(target, frameworks))
            {
                if (!(id.Equals(Newer.Id, StringComparison.OrdinalIgnoreCase) && lost.TryGetValue(id, out var old)
                    && PackageVersionNumber.Lowest(old.Item1) >= Newer.Since && PackageVersionNumber.Lowest(version) < Newer.Since))
                    lost.Remove(id);
            }
        }
        return lost;
    }

    private async Task<IEnumerable<KeyValuePair<string, string>>> BroughtByAsync(PackageTarget target, IReadOnlyList<string> frameworks)
        => target.Id == Destinations.DropInPackage
            ? Destinations.DropInDependencies.Append(new(target.Id, target.Version))
                .Concat(frameworks.Count > 0 && frameworks.All(f => TargetFrameworks.Modern(f) is { Major: >= 8 }) ? [] : Destinations.DropInDependenciesOnStandard)
            : (await _context.Packages.ClosureAsync(target.Id, target.Version, frameworks)).Packages;

    private bool TooOld(Project project, string id, string version)
        => id.Equals(Newer.Id, StringComparison.OrdinalIgnoreCase) && PackageVersionNumber.Lowest(version) < Newer.Since
            && _context.Sources.Mentioning([project], Newer.Word).Any();

    /// <summary>What reaches the project after the move without anything being added.</summary>
    private async Task<(Dictionary<string, string> Packages, bool Complete)> ProvidedAsync(IReadOnlySet<Project> closure, IReadOnlyList<string> frameworks)
    {
        var provided = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var complete = true;
        foreach (var project in closure)
        {
            foreach (var (id, version) in _added.GetValueOrDefault(project, []))
                Provide(id, version);
            if (project.Files.Any(UsesAspNetCore))
                Provide(AspNetCore, "");
            foreach (var target in _replaced[project].Select(r => r.New).OfType<PackageTarget>().Distinct())
            {
                foreach (var (id, version) in await BroughtByAsync(target, frameworks))
                    Provide(id, version);
            }
            foreach (var item in project.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include"))
            {
                foreach (var id in item.Ids.Where(id => !_replaced[project].Any(r => r.OldId.Equals(id, StringComparison.OrdinalIgnoreCase))))
                {
                    var version = PackageUse.Versions(_context.Workspace, project, item, id).FirstOrDefault() ?? "";
                    var (packages, read) = await _context.Packages.ClosureAsync(id, version, frameworks);
                    foreach (var package in packages)
                        Provide(package.Key, package.Value);
                    complete &= read;
                }
            }
        }
        return (provided, complete);

        void Provide(string id, string version)
        {
            if (!provided.TryGetValue(id, out var known) || PackageVersionNumber.Lowest(known) < PackageVersionNumber.Lowest(version))
                provided[id] = version;
        }
    }

    private static bool UsesAspNetCore(MsBuildFile file)
        => file.Root?.Attribute("Sdk")?.Value.StartsWith("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase) == true
            || file.Elements("Sdk").Any(e => e.Attribute("Name")?.Value == "Microsoft.NET.Sdk.Web")
            || file.Elements("FrameworkReference").Any(e => e.Attribute("Include")?.Value == "Microsoft.AspNetCore.App");

    private static bool InAspNetCore(string id)
        => id.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase)
            && !OutsideAspNetCore.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Leaves out a package another one on the list already brings.</summary>
    private async Task<IEnumerable<string>> OutermostAsync(List<string> ids, Dictionary<string, (string Version, Replacement By)> lost, IReadOnlyList<string> frameworks)
    {
        var inner = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            inner.UnionWith((await _context.Packages.ClosureAsync(id, lost[id].Version, frameworks)).Packages.Keys.Where(k => !k.Equals(id, StringComparison.OrdinalIgnoreCase)));
        return ids.Where(id => !inner.Contains(id)).Order(StringComparer.Ordinal);
    }

    private void Reference(Project project, string id, string version)
    {
        var central = PackageUse.IsCentrallyManaged(project);
        Insert(project.File, "PackageReference", central ? $"<PackageReference Include=\"{id}\" />" : $"<PackageReference Include=\"{id}\" Version=\"{version}\" />");
        if (!central || project.PackageItems().Any(i => i.Kind == PackageItemKind.CentralVersion && i.Ids.Contains(id, StringComparer.OrdinalIgnoreCase)))
            return;
        var file = project.Files.First(f => f.PackageItems().Any(i => i.Kind == PackageItemKind.CentralVersion));
        // One entry serves every project, so it has to be the highest version any of them had.
        if (!_central.TryGetValue((file, id), out var known) || PackageVersionNumber.Lowest(known) < PackageVersionNumber.Lowest(version))
            _central[(file, id)] = version;
    }

    /// <summary>Puts an item at the end of the first group that already holds its kind without a condition, or in a new group.</summary>
    private static void Insert(MsBuildFile file, string kind, string item)
    {
        var text = file.Text;
        var newLine = file.File.NewLine;
        var group = file.Elements("ItemGroup").FirstOrDefault(g => !g.SelfClosing && g.Attribute("Condition") is null
            && g.Parent == file.Root && g.Children.Any(c => c.Name.Equals(kind, StringComparison.OrdinalIgnoreCase)));
        if (group is null)
        {
            var end = LineStart(text, file.Root!.CloseStart);
            file.Edits.Insert(end, $"  <ItemGroup>{newLine}    {item}{newLine}  </ItemGroup>{newLine}");
            return;
        }
        var close = LineStart(text, group.CloseStart);
        // A group written on one line gets the item on that line too.
        if (close == group.CloseStart && (close == 0 || text[close - 1] != '\n'))
        {
            file.Edits.Insert(close, item);
            return;
        }
        var sibling = group.Children.Last(c => c.Name.Equals(kind, StringComparison.OrdinalIgnoreCase));
        file.Edits.Insert(close, $"{text[LineStart(text, sibling.Start)..sibling.Start]}{item}{newLine}");
    }

    /// <summary>The start of the line when only blanks stand before the position, and otherwise the position itself.</summary>
    private static int LineStart(string text, int position)
    {
        var start = position;
        while (start > 0 && text[start - 1] is ' ' or '\t')
            start--;
        return start == 0 || text[start - 1] == '\n' ? start : position;
    }
}
