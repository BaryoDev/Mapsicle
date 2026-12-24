namespace Mapsicle.Migrate.Projects;

/// <summary>A project and everything that reaches it: imported files, references, sources.</summary>
internal sealed class Project(MsBuildFile file, string name)
{
    public MsBuildFile File { get; } = file;

    /// <summary>The path relative to the workspace root, with forward slashes.</summary>
    public string Name { get; } = name;

    public string Path => File.Path;

    /// <summary>The project file itself, then every props and targets file it imports.</summary>
    public List<MsBuildFile> Files { get; } = [];

    public List<Project> References { get; } = [];
    public bool HasPackagesConfig { get; set; }

    /// <summary>What the last restore wrote for this project, or null when it was never restored.</summary>
    public string? AssetsFile { get; set; }

    /// <summary>What <see cref="AssetsFile"/> says, or null when there is none to read.</summary>
    public ResolvedGraph? Resolved => _resolved ??= AssetsFile is null ? null : ResolvedGraph.Read(AssetsFile, File.Directory);

    private ResolvedGraph? _resolved;

    /// <summary>False when a file that names packages was saved after the last restore, by this tool or by hand.</summary>
    public bool IsRestoredSinceItsFilesChanged => AssetsFile is not null
        && Closure().SelectMany(p => p.Files).All(f => System.IO.File.GetLastWriteTimeUtc(f.Path) <= System.IO.File.GetLastWriteTimeUtc(AssetsFile));

    public IEnumerable<PackageItem> PackageItems() => Files.SelectMany(f => f.PackageItems());

    /// <summary>The project and every project it references, directly or not.</summary>
    public IReadOnlySet<Project> Closure()
    {
        var seen = new HashSet<Project>();
        var pending = new Stack<Project>([this]);
        while (pending.TryPop(out var next))
        {
            if (!seen.Add(next))
                continue;
            foreach (var reference in next.References)
                pending.Push(reference);
        }
        return seen;
    }

    public bool IsTestProject => PackageItems().Any(i => i.Kind != PackageItemKind.CentralVersion
        && i.Operation == "include"
        && i.Ids.Any(id => id.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)
            || id.Equals("TUnit", StringComparison.OrdinalIgnoreCase)
            || id.Equals("xunit.v3", StringComparison.OrdinalIgnoreCase)));

    public override string ToString() => Name;
}
