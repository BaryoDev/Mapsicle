using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>What every library's move works on.</summary>
internal sealed class MoveContext(Workspace workspace, PackageGraph packages, MigrationReport report, Options options)
{
    public Workspace Workspace { get; } = workspace;
    public SourceSet Sources { get; } = new(workspace);
    public PackageGraph Packages { get; } = packages;
    public MigrationReport Report { get; } = report;
    public Options Options { get; } = options;
}

internal interface ILibraryMove
{
    /// <summary>The name used on the command line.</summary>
    string Name { get; }

    Task PlanAsync(MoveContext context);
}
