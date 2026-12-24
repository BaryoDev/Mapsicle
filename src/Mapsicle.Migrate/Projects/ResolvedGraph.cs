using System.Text.Json;

namespace Mapsicle.Migrate.Projects;

/// <summary>What one restore resolved, read from obj/project.assets.json, for each framework it was asked for.</summary>
internal sealed class ResolvedGraph
{
    public sealed record Library(string Id, string Version, bool IsProject, string? ProjectPath, IReadOnlyList<(string Id, string Range)> Needs);

    /// <param name="Roots">What the project asks for itself, projects included.</param>
    public sealed record Framework(IReadOnlyList<(string Id, string Range)> Roots, IReadOnlyDictionary<string, Library> Libraries);

    /// <param name="Owner">The path of the last project on the way, or null when it is the project itself.</param>
    /// <param name="Packages">The packages from that project to the one looked for, itself included.</param>
    public sealed record Chain(string? Owner, IReadOnlyList<string> Packages, string Version);

    private ResolvedGraph(IReadOnlyList<Framework> frameworks) => Frameworks = frameworks;

    public IReadOnlyList<Framework> Frameworks { get; }

    /// <summary>Null when the file is not one a finished restore of this project wrote. Projects in one folder share it.</summary>
    public static ResolvedGraph? Read(string assetsFile, string projectPath)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(assetsFile));
            var root = document.RootElement;
            if (!IsOf(root, projectPath))
                return null;
            var projectDirectory = Path.GetDirectoryName(projectPath)!;
            var frameworks = root.GetProperty("targets").EnumerateObject()
                .Select(t => new Framework(RootsOf(root, t.Name), LibrariesOf(root, t.Value, projectDirectory))).ToList();
            return new ResolvedGraph(frameworks);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Compared by file name, since the restore may have run on another machine or in another folder.</summary>
    private static bool IsOf(JsonElement root, string projectPath)
        => !root.TryGetProperty("project", out var project) || !project.TryGetProperty("restore", out var restore) || !restore.TryGetProperty("projectPath", out var path)
            || path.GetString()!.Split('/', '\\')[^1].Equals(Path.GetFileName(projectPath), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The shortest way to a package through each package a project asks for. Every project on the way
    /// is looked into, and <paramref name="drops"/> says which of a project's own references are gone.
    /// Those may have lifted a version, so a package is judged by what the project or package before it
    /// asks for when <paramref name="asAsked"/> is set, and by what the restore settled on otherwise.
    /// </summary>
    public IReadOnlyList<Chain> ChainsTo(Func<Library, bool> wanted, Func<string?, string, bool> drops, bool asAsked)
    {
        var found = new List<Chain>();
        foreach (var framework in Frameworks)
        {
            var projects = new Queue<(string? Path, IReadOnlyList<(string Id, string Range)> Asks)>([(null, framework.Roots)]);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (projects.TryDequeue(out var project))
            {
                foreach (var ask in project.Asks.Where(a => !drops(project.Path, a.Id)))
                {
                    if (!framework.Libraries.TryGetValue(ask.Id, out var library))
                        continue;
                    if (library.IsProject)
                    {
                        if (visited.Add(library.Id))
                            projects.Enqueue((library.ProjectPath, library.Needs));
                    }
                    else if (Shortest(framework, asAsked ? AsAsked(library, ask.Range) : library, wanted, asAsked) is { } packages
                        && !found.Any(c => c.Owner == project.Path && c.Packages.SequenceEqual(packages.Select(p => p.Id))))
                    {
                        found.Add(new Chain(project.Path, [.. packages.Select(p => p.Id)], packages[^1].Version));
                    }
                }
            }
        }
        return found;
    }

    private static List<Library>? Shortest(Framework framework, Library from, Func<Library, bool> wanted, bool asAsked)
    {
        var pending = new Queue<List<Library>>([[from]]);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { from.Id };
        while (pending.TryDequeue(out var path))
        {
            if (wanted(path[^1]))
                return path;
            foreach (var need in path[^1].Needs)
            {
                if (!framework.Libraries.TryGetValue(need.Id, out var next))
                    continue;
                if (asAsked)
                    next = AsAsked(next, need.Range);
                // Another package on the way can ask for a higher version of one that was seen.
                if (wanted(next))
                    return [.. path, next];
                if (seen.Add(next.Id))
                    pending.Enqueue([.. path, next]);
            }
        }
        return null;
    }

    private static Library AsAsked(Library library, string range)
        => PackageVersionNumber.Lowest(range) is { } lowest ? library with { Version = lowest.ToString() } : library;

    private static List<(string Id, string Range)> RootsOf(JsonElement root, string target)
    {
        if (!root.TryGetProperty("projectFileDependencyGroups", out var groups))
            return [];
        // A target for one runtime is named "net8.0/linux-x64" and asks for the same as "net8.0".
        var asked = groups.TryGetProperty(target.Split('/')[0], out var own) ? [own] : groups.EnumerateObject().Select(g => g.Value);
        return asked.SelectMany(g => g.EnumerateArray()).Select(line => line.GetString()!.Split(' ', 2))
            .Select(line => (Id: line[0], Range: line.Length > 1 ? line[1] : "")).DistinctBy(ask => ask.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Dictionary<string, Library> LibrariesOf(JsonElement root, JsonElement target, string projectDirectory)
    {
        var found = new Dictionary<string, Library>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in target.EnumerateObject())
        {
            var name = entry.Name.Split('/');
            var isProject = entry.Value.TryGetProperty("type", out var type) && type.GetString() == "project";
            string? path = null;
            if (isProject && root.TryGetProperty("libraries", out var libraries) && libraries.TryGetProperty(entry.Name, out var details) && details.TryGetProperty("msbuildProject", out var project))
                path = Path.GetFullPath(Path.Combine(projectDirectory, project.GetString()!.Replace('\\', '/')));
            var needs = entry.Value.TryGetProperty("dependencies", out var dependencies)
                ? dependencies.EnumerateObject().Select(d => (d.Name, d.Value.GetString() ?? "")).ToList()
                : [];
            found[name[0]] = new Library(name[0], name.Length > 1 ? name[1] : "", isProject, path, needs);
        }
        return found;
    }
}
