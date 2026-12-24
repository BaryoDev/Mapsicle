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

    private readonly ConcurrentDictionary<string, Task<IReadOnlyList<(string Id, string Version)>?>> _dependencies = new(StringComparer.OrdinalIgnoreCase);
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
                foreach (var dependency in dependencies)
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

    private Task<IReadOnlyList<(string Id, string Version)>?> DependenciesAsync(string id, string version)
        => _dependencies.GetOrAdd($"{id}/{version}", _ => ReadAsync(id.ToLowerInvariant(), version.ToLowerInvariant()));

    private async Task<IReadOnlyList<(string, string)>?> ReadAsync(string id, string version)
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

    private List<(string, string)>? ReadLocal(string id, string version)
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

    private static List<(string, string)>? Parse(string nuspec)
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

    internal static List<(string, string)> ParseNuspec(string text)
        => XmlTree.Parse(text).DescendantsAndSelf()
            .Where(e => e.Name.Equals("dependency", StringComparison.OrdinalIgnoreCase) && e.Attribute("id") is not null)
            .Select(e => (e.Attribute("id")!.Value, PackageVersionText(e.Attribute("version")?.Value)))
            .Distinct()
            .ToList();

    public void Dispose()
    {
        _feeds?.Dispose();
        _slots.Dispose();
    }
}
