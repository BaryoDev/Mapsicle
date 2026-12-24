using System.Collections.Concurrent;
using System.Text.Json;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Projects;

internal enum Dependence
{
    No,
    Yes,
    Unknown,
}

/// <summary>
/// One line of a nuspec. The framework is the group it stands in, as the nuspec writes it. A group
/// with nothing in it is kept as a line without an id, since it still wins over a group further away.
/// </summary>
internal sealed record PackageDependency(string Id, string Version, string Framework)
{
    public const string FrameworkPrefix = "framework:";
    public bool IsFramework => Id.StartsWith(FrameworkPrefix, StringComparison.Ordinal);
}

internal sealed record DependenceAnswer(Dependence Result, string? Through);

/// <summary>
/// Answers whether a package brings another package with it, by reading nuspec files: what the last
/// restore resolved first, then the local package folder, then the feed.
/// </summary>
internal sealed class PackageGraph : IDisposable
{
    // Packages from these owners are published by Microsoft and have never depended on a mapper, a
    // mediator or an assertion library. Skipping them is what keeps the walk to a few requests.
    private static readonly string[] SkippedPrefixes =
        ["System.", "Microsoft.", "runtime.", "NETStandard.", "xunit", "coverlet.", "Newtonsoft."];

    private readonly ConcurrentDictionary<string, Task<IReadOnlyList<PackageDependency>?>> _dependencies = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _slots = new(8);
    private readonly List<string> _packages;
    private readonly string? _localFeed;
    private readonly PackageFeeds? _feeds;

    /// <param name="offline">Whether only what is on this machine may be read.</param>
    /// <param name="packagesFolder">The package folder to read in place of the machine's own.</param>
    /// <param name="source">An extra feed, as a folder or as the URL of a v3 service index.</param>
    /// <param name="fallbackFolders">Further package folders a restore on this machine used.</param>
    public PackageGraph(bool offline, string? packagesFolder = null, string? source = null, IEnumerable<string>? fallbackFolders = null)
    {
        _packages =
        [
            packagesFolder
                ?? Environment.GetEnvironmentVariable("NUGET_PACKAGES")
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
            .. (Environment.GetEnvironmentVariable("NUGET_FALLBACK_PACKAGES") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
            .. fallbackFolders ?? [],
        ];
        _localFeed = source is not null && Directory.Exists(source) ? source : null;
        _feeds = offline ? null : new PackageFeeds(_localFeed is null ? source : null);
    }

    /// <summary>Why the extra feed cannot be used, or null when it can or there is none.</summary>
    public async Task<string?> FeedProblemAsync() => _feeds is null ? null : await _feeds.ProblemAsync();

    /// <summary>
    /// The path from a package to one of <paramref name="targets"/>, or null when it does not reach
    /// any. Unknown when a nuspec on the way could not be read.
    /// </summary>
    public async Task<DependenceAnswer> DependsOnAsync(string id, string? version, IReadOnlySet<string> targets, Func<string, Version?, bool> counts)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var level = new List<(string Id, string Version, string Path)> { (id, PackageVersionText(version), id) };
        var unknown = false;
        while (level.Count > 0)
        {
            var asked = level.Where(p => seen.Add(p.Id)).ToList();
            var answers = await Task.WhenAll(asked.Select(p => DependenciesAsync(p.Id, p.Version)));
            level = [];
            for (var i = 0; i < asked.Count; i++)
            {
                if (answers[i] is not { } dependencies)
                {
                    unknown = true;
                    continue;
                }
                foreach (var dependency in dependencies.Where(d => d.Id.Length > 0 && !d.IsFramework))
                {
                    var path = $"{asked[i].Path} -> {dependency.Id}";
                    if (targets.Contains(dependency.Id) && counts(dependency.Id, PackageVersionNumber.Lowest(dependency.Version)))
                        return new DependenceAnswer(Dependence.Yes, path);
                    if (!Skipped(dependency.Id))
                        level.Add((dependency.Id, dependency.Version, path));
                }
            }
        }
        return new DependenceAnswer(unknown ? Dependence.Unknown : Dependence.No, null);
    }

    /// <summary>The newest release of a package when it no longer brings the targets, so that upgrading it is a way out.</summary>
    public async Task<string?> NewestWithoutAsync(string id, IReadOnlySet<string> targets, Func<string, Version?, bool> counts)
    {
        if (_feeds is null || await _feeds.NewestAsync(id.ToLowerInvariant()) is not { } newest)
            return null;
        return (await DependsOnAsync(id, newest, targets, counts)).Result == Dependence.No ? newest : null;
    }

    public static bool Skipped(string id) => SkippedPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The packages the last restore resolved that depend on one of <paramref name="targets"/>, from
    /// obj/project.assets.json. Null when the project was never restored.
    /// </summary>
    public static IReadOnlyList<(string Id, string DependsOn)>? FromAssets(Project project, IReadOnlySet<string> targets, Func<string, Version?, bool> counts)
    {
        if (project.AssetsFile is not { } path)
            return null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var found = new List<(string, string)>();
            foreach (var target in document.RootElement.GetProperty("targets").EnumerateObject())
            {
                foreach (var library in target.Value.EnumerateObject())
                {
                    if (library.Value.TryGetProperty("type", out var type) && type.GetString() == "project")
                        continue;
                    if (!library.Value.TryGetProperty("dependencies", out var dependencies))
                        continue;
                    var libraryId = library.Name.Split('/')[0];
                    foreach (var dependency in dependencies.EnumerateObject())
                    {
                        if (targets.Contains(dependency.Name) && !targets.Contains(libraryId)
                            && counts(dependency.Name, PackageVersionNumber.Lowest(dependency.Value.GetString()))
                            && !found.Contains((libraryId, dependency.Name)))
                            found.Add((libraryId, dependency.Name));
                    }
                }
            }
            return found;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The package folders a restore wrote down, the fallback ones included.</summary>
    public static IEnumerable<string> PackageFolders(Project project)
    {
        if (project.AssetsFile is not { } path)
            return [];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.TryGetProperty("packageFolders", out var folders)
                ? folders.EnumerateObject().Select(f => f.Name).ToList()
                : [];
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    private static string PackageVersionText(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return "";
        var text = version.Trim().TrimStart('[', '(').TrimEnd(']', ')').Split(',')[0].Trim();
        return text;
    }

    private Task<IReadOnlyList<PackageDependency>?> DependenciesAsync(string id, string version)
        => _dependencies.GetOrAdd($"{id}/{version}", _ => ReadAsync(id.ToLowerInvariant(), version.ToLowerInvariant()));

    private async Task<IReadOnlyList<PackageDependency>?> ReadAsync(string id, string version)
    {
        await _slots.WaitAsync();
        try
        {
            return ReadLocal(id, version) ?? (_feeds is null ? null : await _feeds.NuspecAsync(id, version) is { } nuspec ? Parse(nuspec) : null);
        }
        finally
        {
            _slots.Release();
        }
    }

    private List<PackageDependency>? ReadLocal(string id, string version)
    {
        var exact = version.Length == 0 ? null : _packages.Select(f => System.IO.Path.Combine(f, id, version, id + ".nuspec")).FirstOrDefault(File.Exists);
        if (exact is not null)
            return ParseNuspec(File.ReadAllText(exact));
        if (_localFeed is null)
            return null;
        var package = Directory.EnumerateFiles(_localFeed, "*.nupkg")
            .FirstOrDefault(f => System.IO.Path.GetFileName(f).Equals($"{id}.{version}.nupkg", StringComparison.OrdinalIgnoreCase));
        if (package is null)
            return null;
        using var archive = System.IO.Compression.ZipFile.OpenRead(package);
        var entry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        if (entry is null)
            return null;
        using var reader = new StreamReader(entry.Open());
        return ParseNuspec(reader.ReadToEnd());
    }

    private static List<PackageDependency>? Parse(string nuspec)
    {
        try
        {
            return ParseNuspec(nuspec);
        }
        catch (XmlSyntaxException)
        {
            return null;
        }
    }

    internal static List<PackageDependency> ParseNuspec(string text)
        => XmlTree.Parse(text).DescendantsAndSelf().Select(Line).OfType<PackageDependency>().Distinct().ToList();

    private static PackageDependency? Line(XmlElementSpan element) => element.Name.ToLowerInvariant() switch
    {
        "dependency" when element.Attribute("id") is { } id => new(id.Value, PackageVersionText(element.Attribute("version")?.Value), Framework(element)),
        "frameworkreference" when element.Attribute("name") is { } name => new(PackageDependency.FrameworkPrefix + name.Value, "", Framework(element)),
        "group" when element.Parent?.Name.Equals("dependencies", StringComparison.OrdinalIgnoreCase) == true => new("", "", element.Attribute("targetFramework")?.Value ?? ""),
        _ => null,
    };

    private static string Framework(XmlElementSpan element)
        => element.Parent is { } parent && parent.Name.Equals("group", StringComparison.OrdinalIgnoreCase)
            ? parent.Attribute("targetFramework")?.Value ?? "" : "";

    /// <summary>
    /// Everything a package brings, itself included, for a project on these frameworks, with the
    /// highest version anything asks for. Complete is false when a nuspec could not be read.
    /// </summary>
    public async Task<(Dictionary<string, string> Packages, bool Complete)> ClosureAsync(string id, string version, IReadOnlyList<string> frameworks)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var complete = true;
        var level = new List<(string Id, string Version)> { (id, PackageVersionText(version)) };
        while (level.Count > 0)
        {
            var asked = level.Where(p => Raises(p.Id, p.Version)).ToList();
            var answers = await Task.WhenAll(asked.Where(p => !p.Id.StartsWith(PackageDependency.FrameworkPrefix, StringComparison.Ordinal)).Select(p => DependenciesAsync(p.Id, p.Version)));
            complete &= answers.All(a => a is not null);
            level = answers.OfType<IReadOnlyList<PackageDependency>>()
                .SelectMany(a => frameworks.Count == 0 ? a : frameworks.SelectMany(f => TargetFrameworks.Nearest(f, a)))
                .Where(d => d.Id.Length > 0 && !PartOfTheRuntime(d.Id))
                .Select(d => (d.Id, d.Version)).Distinct().ToList();
        }
        return (found, complete);

        bool Raises(string package, string asked)
        {
            if (found.TryGetValue(package, out var known) && PackageVersionNumber.Lowest(known) >= (PackageVersionNumber.Lowest(asked) ?? new Version(0, 0)))
                return false;
            found[package] = asked;
            return true;
        }
    }

    private static bool PartOfTheRuntime(string id)
        => new[] { "System.", "runtime.", "NETStandard.", "Microsoft.NETCore.", "Microsoft.CSharp", "Microsoft.Win32." }
            .Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>The version the last restore settled on for a package, or null when that is not known.</summary>
    public static string? ResolvedVersion(Project project, string id)
    {
        if (project.AssetsFile is not { } path)
            return null;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.GetProperty("targets").EnumerateObject()
                .SelectMany(t => t.Value.EnumerateObject().Select(l => l.Name.Split('/')))
                .Where(l => l.Length == 2 && l[0].Equals(id, StringComparison.OrdinalIgnoreCase))
                .Select(l => l[1]).OrderBy(PackageVersionNumber.Lowest).LastOrDefault();
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        _feeds?.Dispose();
        _slots.Dispose();
    }
}
