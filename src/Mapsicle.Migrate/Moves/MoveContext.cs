using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// A package one project stops referencing. Family is every package of the library, itself included.
/// New is null when nothing takes its place.
/// </summary>
internal sealed record Replacement(string Library, IReadOnlySet<string> Family, Project Project, string OldId, string OldVersion, PackageTarget? New);

/// <summary>What every library's move works on.</summary>
internal sealed class MoveContext(Workspace workspace, PackageGraph packages, MigrationReport report, Options options)
{
    public Workspace Workspace { get; } = workspace;
    public SourceSet Sources { get; } = new(workspace);
    public PackageGraph Packages { get; } = packages;
    public MigrationReport Report { get; } = report;
    public Options Options { get; } = options;

    /// <summary>Files that did not come from a build, relative to the root: what git has, and everything outside bin and obj.</summary>
    public required IReadOnlyCollection<string> CheckedInFiles { get; init; }

    private readonly SortedDictionary<string, SortedSet<string>> _unread = new(StringComparer.OrdinalIgnoreCase);

    public void NoteUnread(string package, Project project)
    {
        if (!_unread.TryGetValue(package, out var projects))
            _unread[package] = projects = new(StringComparer.Ordinal);
        projects.Add(project.Name);
    }

    /// <summary>Every move asks about the same packages, so this is one note for each package after the last of them.</summary>
    public void ReportUnread()
    {
        foreach (var (package, projects) in _unread)
            Report.Add("packages", FindingKind.Note, package, $"its dependencies could not all be read, so a package that brings an old library back would not have been noticed. Used by {string.Join(", ", projects)}.");
    }

    /// <summary>What the moves so far decided, for the steps that need all of them together.</summary>
    public List<Replacement> Replacements { get; } = [];

    /// <summary>The libraries this run replaces, to look for once the code has moved.</summary>
    public List<WatchedLibrary> Watched { get; } = [];
}

internal interface ILibraryMove
{
    /// <summary>The name used on the command line.</summary>
    string Name { get; }

    Task PlanAsync(MoveContext context);
}
