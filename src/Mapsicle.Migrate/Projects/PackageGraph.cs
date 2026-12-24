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
    private readonly HttpClient? _http;
    private readonly string _packages;
    private readonly string? _localFeed;

    public PackageGraph(bool offline, string? packagesFolder = null, string? localFeed = null)
    {
        _packages = packagesFolder
            ?? Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        _localFeed = localFeed is not null && Directory.Exists(localFeed) ? localFeed : null;
        _http = offline ? null : new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    }

    /// <summary>
    /// The path from a package to one of <paramref name="targets"/>, or null when it does not reach
    /// any. Unknown when a nuspec on the way could not be read.
    /// </summary>
    public async Task<DependenceAnswer> DependsOnAsync(string id, string? version, IReadOnlySet<string> targets)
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
                    if (targets.Contains(dependency.Id))
                        return new DependenceAnswer(Dependence.Yes, path);
                    if (!Skipped(dependency.Id))
                        level.Add((dependency.Id, dependency.Version, path));
                }
            }
        }
        return new DependenceAnswer(unknown ? Dependence.Unknown : Dependence.No, null);
    }

    public static bool Skipped(string id) => SkippedPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The packages the last restore resolved that depend on one of <paramref name="targets"/>, from
    /// obj/project.assets.json. Null when the project was never restored.
    /// </summary>
    public static IReadOnlyList<(string Id, string DependsOn)>? FromAssets(Project project, IReadOnlySet<string> targets)
    {
        var path = System.IO.Path.Combine(project.File.Directory, "obj", "project.assets.json");
        if (!File.Exists(path))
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
                        if (targets.Contains(dependency.Name) && !targets.Contains(libraryId) && !found.Contains((libraryId, dependency.Name)))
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
            return ReadLocal(id, version) ?? await ReadFeedAsync(id, version);
        }
        finally
        {
            _slots.Release();
        }
    }

    private List<(string, string)>? ReadLocal(string id, string version)
    {
        var folder = System.IO.Path.Combine(_packages, id);
        if (Directory.Exists(folder))
        {
            var exact = System.IO.Path.Combine(folder, version, id + ".nuspec");
            if (version.Length > 0 && File.Exists(exact))
                return ParseNuspec(File.ReadAllText(exact));
        }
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

    private async Task<IReadOnlyList<(string, string)>?> ReadFeedAsync(string id, string version)
    {
        if (_http is null)
            return null;
        try
        {
            var resolved = await ResolveAsync(id, version);
            if (resolved is null)
                return null;
            var nuspec = await _http.GetStringAsync($"https://api.nuget.org/v3-flatcontainer/{id}/{resolved}/{id}.nuspec");
            return ParseNuspec(nuspec);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException or XmlSyntaxException or JsonException)
        {
            return null;
        }
    }

    private async Task<string?> ResolveAsync(string id, string version)
    {
        if (version.Length > 0 && !version.Contains('*') && version.Count(c => c == '.') >= 2)
            return version;
        var index = await _http!.GetStringAsync($"https://api.nuget.org/v3-flatcontainer/{id}/index.json");
        using var document = JsonDocument.Parse(index);
        var versions = document.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString()!).ToList();
        var prefix = version.TrimEnd('*').TrimEnd('.');
        return versions.LastOrDefault(v => !v.Contains('-') && (prefix.Length == 0 || v == prefix || v.StartsWith(prefix + ".", StringComparison.Ordinal)));
    }

    internal static List<(string, string)> ParseNuspec(string text)
        => XmlTree.Parse(text).DescendantsAndSelf()
            .Where(e => e.Name.Equals("dependency", StringComparison.OrdinalIgnoreCase) && e.Attribute("id") is not null)
            .Select(e => (e.Attribute("id")!.Value, PackageVersionText(e.Attribute("version")?.Value)))
            .Distinct()
            .ToList();

    public void Dispose()
    {
        _http?.Dispose();
        _slots.Dispose();
    }
}
