using System.Text.RegularExpressions;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Projects;

/// <summary>Every project and MSBuild file under one folder, and how they reach each other.</summary>
internal sealed partial class Workspace
{
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", "bin", "obj", "node_modules", "TestResults",
    };

    private const string OlderCentralSdk = "Microsoft.Build.CentralPackageVersions";

    private readonly Dictionary<string, MsBuildFile> _files = new(PathComparer);

    private Workspace(string root) => Root = root;

    public static StringComparer PathComparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public string Root { get; }
    public IReadOnlyCollection<MsBuildFile> Files => _files.Values;
    public List<Project> Projects { get; } = [];

    /// <summary>The projects the command was pointed at. Projects joined to them may move as well.</summary>
    public HashSet<Project> Selected { get; } = [];
    public PropertyTable Properties { get; private set; } = new([]);

    /// <summary>Every other file under the root, for the few places outside MSBuild that name a package.</summary>
    public List<string> OtherFiles { get; } = [];

    public string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    public static Workspace Open(string target)
    {
        target = Path.GetFullPath(target);
        var isFolder = Directory.Exists(target);
        var folder = isFolder ? target : Path.GetDirectoryName(target)!;
        // A solution or project shares its version files with its siblings, so the whole repository
        // is read even when only a part of it was asked for.
        var workspace = new Workspace(isFolder ? target : RepositoryRoot(folder) ?? folder);
        workspace.ReadFiles();
        workspace.Properties = new PropertyTable(workspace.Files);
        workspace.LinkProjects();
        foreach (var project in workspace.Projects)
            project.AssetsFile = workspace.FindAssets(project);
        workspace.Select(target, isFolder);
        return workspace;
    }

    public static string? RepositoryRoot(string folder)
    {
        for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
        {
            var git = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
                return directory.FullName;
        }
        return null;
    }

    private void ReadFiles()
    {
        foreach (var path in EnumerateFiles(Root))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".proj")
                _files[path] = MsBuildFile.Load(path);
            else
                OtherFiles.Add(path);
        }

        // Pointing at a subfolder must still see the version files above it.
        var repository = RepositoryRoot(Root);
        for (var above = Path.GetDirectoryName(Root); repository is not null && above is not null && above.Length >= repository.Length; above = Path.GetDirectoryName(above))
        {
            foreach (var path in Directory.EnumerateFiles(above).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".props" or ".targets"))
                _files[path] = MsBuildFile.Load(path);
        }
    }

    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal))
            yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            var info = new DirectoryInfo(child);
            if (SkippedDirectories.Contains(info.Name) || info.LinkTarget is not null)
                continue;
            foreach (var file in EnumerateFiles(child))
                yield return file;
        }
    }

    private void LinkProjects()
    {
        var byPath = new Dictionary<string, Project>(PathComparer);
        foreach (var file in _files.Values.Where(f => Path.GetExtension(f.Path).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj"))
        {
            var project = new Project(file, Relative(file.Path))
            {
                HasPackagesConfig = File.Exists(Path.Combine(file.Directory, "packages.config")),
            };
            Projects.Add(project);
            byPath[file.Path] = project;
        }

        foreach (var project in Projects)
        {
            project.Files.AddRange(ImportsOf(project.File));
            foreach (var file in project.Files)
            {
                foreach (var reference in file.Elements("ProjectReference"))
                {
                    if (reference.Attribute("Include") is not { } include)
                        continue;
                    foreach (var path in include.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .SelectMany(p => ResolvePaths(p, file, project.File)))
                    {
                        if (byPath.TryGetValue(path, out var target) && target != project && !project.References.Contains(target))
                            project.References.Add(target);
                    }
                }
            }
        }
    }

    private List<MsBuildFile> ImportsOf(MsBuildFile project)
    {
        var found = new List<MsBuildFile>();
        Visit(project);
        foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
        {
            if (FileAbove(name, project.Directory) is { } file)
                Visit(file);
        }
        if (found.Any(NamesOlderCentralSdk))
        {
            foreach (var file in OlderCentralFiles(found, project).ToList())
            {
                file.HoldsOlderCentralVersions = true;
                Visit(file);
            }
        }
        return found;

        void Visit(MsBuildFile file)
        {
            if (found.Contains(file))
                return;
            found.Add(file);
            foreach (var import in file.Elements("Import"))
            {
                if (import.Attribute("Sdk") is not null || import.Attribute("Project") is not { } target)
                    continue;
                foreach (var path in ResolvePaths(target.Value, file, project))
                {
                    if (_files.TryGetValue(path, out var imported))
                        Visit(imported);
                }
            }
        }
    }

    /// <summary>An SDK is named in an element of its own, in an import, or beside others in the project's Sdk attribute.</summary>
    private static bool NamesOlderCentralSdk(MsBuildFile file)
        => file.Elements("Sdk").Select(e => e.Attribute("Name")).Concat(file.Elements("Import").Select(e => e.Attribute("Sdk"))).Append(file.Root?.Attribute("Sdk"))
            .OfType<XmlAttributeSpan>().SelectMany(a => a.Value.Split(';', StringSplitOptions.TrimEntries))
            .Any(sdk => sdk.Split('/')[0].Equals(OlderCentralSdk, StringComparison.OrdinalIgnoreCase));

    /// <summary>The file that SDK reads: the one CentralPackagesFile names, or the nearest Packages.props.</summary>
    private IEnumerable<MsBuildFile> OlderCentralFiles(IReadOnlyList<MsBuildFile> found, MsBuildFile project)
    {
        var named = found.SelectMany(f => f.Elements("CentralPackagesFile").SelectMany(e => ResolvePaths(e.InnerText(f.Text), f, project))).ToList();
        return named.Count > 0
            ? named.Select(p => _files.GetValueOrDefault(p)).OfType<MsBuildFile>()
            : FileAbove("Packages.props", project.Directory) is { } nearest ? [nearest] : [];
    }

    private MsBuildFile? FileAbove(string name, string directory)
    {
        for (var at = directory; at is not null; at = Path.GetDirectoryName(at))
        {
            if (_files.TryGetValue(Path.Combine(at, name), out var file))
                return file;
        }
        return null;
    }

    private IEnumerable<string> ResolvePaths(string raw, MsBuildFile file, MsBuildFile project)
    {
        if (FileAboveCall().Match(raw) is { Success: true } above)
        {
            var name = above.Groups["name"].Value;
            var start = above.Groups["from"].Success ? KnownDirectories(above.Groups["from"].Value, file, project) : file.Directory;
            var from = Path.GetFullPath(Path.Combine(file.Directory, start.Replace('\\', '/')));
            return FileAbove(name, from) is { } found ? [found.Path] : [];
        }

        var candidates = Properties.Expand(KnownDirectories(raw, file, project));
        // A path built from a property only MSBuild knows still ends in a file name.
        if (candidates.Count == 0 || candidates.Any(c => c.Contains("$(", StringComparison.Ordinal)))
        {
            var fileName = raw[(raw.LastIndexOfAny(['/', '\\', ')']) + 1)..];
            if (fileName.Length == 0 || fileName.Contains('*'))
                return [];
            if (Path.GetDirectoryName(file.Directory) is { } parent && FileAbove(fileName, parent) is { } nearest)
                return [nearest.Path];
            return _files.Keys.Where(k => PathComparer.Equals(Path.GetFileName(k), fileName));
        }
        return candidates.SelectMany(c => Glob(Path.GetFullPath(Path.Combine(file.Directory, c.Replace('\\', '/')))));
    }

    /// <summary>obj, a folder set with BaseIntermediateOutputPath, or the shared artifacts folder of UseArtifactsOutput.</summary>
    private string? FindAssets(Project project)
    {
        const string fileName = "project.assets.json";
        var name = Path.GetFileNameWithoutExtension(project.Path);
        var moved = project.Files
            .SelectMany(f => new[] { "BaseIntermediateOutputPath", "MSBuildProjectExtensionsPath" }.SelectMany(f.Elements)
                .SelectMany(e => Properties.Expand(KnownDirectories(e.InnerText(f.Text), f, project.File))))
            .Where(p => !p.Contains("$(", StringComparison.Ordinal))
            .Select(p => Path.Combine(project.File.Directory, p.Replace('\\', '/'), fileName));
        var artifacts = project.Files.SelectMany(f => f.Elements("ArtifactsPath")
                .SelectMany(e => Properties.Expand(KnownDirectories(e.InnerText(f.Text), f, project.File))))
            .Where(p => !p.Contains("$(", StringComparison.Ordinal))
            .Select(p => Path.Combine(project.File.Directory, p.Replace('\\', '/')))
            .Concat(project.Files.Where(f => !f.IsProject).Select(f => Path.Combine(f.Directory, "artifacts")))
            .Select(p => Path.Combine(p, "obj", name, fileName));
        return moved.Concat(artifacts).Append(Path.Combine(project.File.Directory, "obj", fileName)).FirstOrDefault(File.Exists);
    }

    private IEnumerable<string> Glob(string path)
    {
        if (!path.Contains('*'))
            return [path];
        var pattern = "^" + Regex.Escape(path).Replace(@"\*\*/", "(.*/)?").Replace(@"\*", "[^/]*") + "$";
        return _files.Keys.Where(k => Regex.IsMatch(k.Replace('\\', '/'), pattern));
    }

    private static string KnownDirectories(string text, MsBuildFile file, MsBuildFile project)
        => text
            .Replace("$(MSBuildThisFileDirectory)", file.Directory + "/", StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectDirectory)", project.Directory, StringComparison.OrdinalIgnoreCase)
            .Replace("$(MSBuildProjectName)", Path.GetFileNameWithoutExtension(project.Path), StringComparison.OrdinalIgnoreCase);

    private void Select(string target, bool isFolder)
    {
        if (isFolder)
        {
            Selected.UnionWith(Projects);
            return;
        }

        var extension = Path.GetExtension(target).ToLowerInvariant();
        if (extension is ".sln" or ".slnx" or ".slnf")
        {
            var folder = Path.GetDirectoryName(target)!;
            var text = File.ReadAllText(target);
            var listed = QuotedProject().Matches(text)
                .Select(m => Path.GetFullPath(Path.Combine(folder, m.Groups[1].Value.Replace("\\\\", "/").Replace('\\', '/'))))
                .ToHashSet(PathComparer);
            foreach (var project in Projects.Where(p => listed.Contains(p.Path)))
                Selected.UnionWith(project.Closure());
            return;
        }

        foreach (var project in Projects.Where(p => PathComparer.Equals(p.Path, target)))
            Selected.UnionWith(project.Closure());
    }

    [GeneratedRegex("""["']([^"'\r\n]+\.(?:cs|fs|vb)proj)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex QuotedProject();

    [GeneratedRegex(@"\$\(\[MSBuild\]::GetPathOfFileAbove\(\s*'?(?<name>[^',)]+?)'?\s*(?:,\s*'?(?<from>.+?)'?\s*)?\)\)", RegexOptions.IgnoreCase)]
    private static partial Regex FileAboveCall();
}
