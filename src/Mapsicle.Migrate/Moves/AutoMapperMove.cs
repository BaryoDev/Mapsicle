using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>Replaces AutoMapper with the drop-in, which keeps the namespaces and type names.</summary>
internal sealed class AutoMapperMove : LibraryMove
{
    public override string Name => "automapper";
    protected override string Library => "AutoMapper";
    protected override bool MovesWithoutVersion => true;

    private static readonly HashSet<string> OwnIds = new(StringComparer.OrdinalIgnoreCase) { "AutoMapper", "AutoMapper.Extensions.Microsoft.DependencyInjection" };

    protected override PackageMap CreateMap(MoveContext context)
    {
        var target = new PackageTarget(Destinations.DropInPackage, context.Options.PackageVersion ?? Destinations.DefaultDropInVersion);
        return new PackageMap(Library,
        [
            new("AutoMapper", target),
            new("AutoMapper.Extensions.Microsoft.DependencyInjection", target),
        ]);
    }

    /// <summary>Every version moves. The free ones have published crash advisories and no fix.</summary>
    protected override string? LeftAlone(string id, Version? version) => null;

    protected override IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        var (lowest, highest) = CompiledAgainst(context, project);
        var found = Enumerable.Empty<string>();
        if (highest >= 15)
            found = found.Concat(AutoMapperPaidShape.Licence.Blockers(context, project));
        if (lowest < 9)
            found = found.Concat(RemovedApi.Before9(context, project));
        if (lowest < 11)
            found = found.Concat(EarlierAutoMapper.Blockers(context, project));
        if (lowest < 12)
            found = found.Concat(EarlierAutoMapper.ConventionBlockers(context, project));
        return found;
    }

    protected override void MoveSources(MoveContext context, IReadOnlySet<Project> projects)
    {
        AssemblyNameStrings.Rewrite(context, projects);
        var versions = projects.ToDictionary(p => p, p => CompiledAgainst(context, p));
        AutoMapperPaidShape.Rewrite(context, projects.Where(p => versions[p].Highest >= 15).ToHashSet());
        EarlierAutoMapper.Rewrite(context, projects.Where(p => versions[p].Lowest < 11).ToHashSet());
        foreach (var project in projects.Where(p => versions[p].Lowest < 9 && PackageUse.References(p, OwnIds).Any()))
        {
            context.Report.Add(Library, FindingKind.Note, project.Name,
                "version 8 and earlier made a map for a pair nobody configured. Version 9 stopped, and the drop-in does the same, so a pair without a CreateMap now throws. Check code your tests do not reach.");
        }
    }

    /// <summary>
    /// The major versions the project's code was compiled against. NuGet settles on the highest one its
    /// own reference or a referenced project asks for, so an older project below it does not count.
    /// Lowest and highest differ when a condition gives one project two versions.
    /// </summary>
    private static (int? Lowest, int? Highest) CompiledAgainst(MoveContext context, Project project)
    {
        var asked = project.Closure().SelectMany(p => new[]
        {
            VersionsOf(context, p, "AutoMapper").Select(v => v.Major).ToList(),
            VersionsOf(context, p, "AutoMapper.Extensions.Microsoft.DependencyInjection").Select(v => FromRegistration(v.Major)).ToList(),
        }).Where(v => v.Count > 0).ToList();
        return asked.Count == 0 ? (null, null) : (asked.Max(v => v.Min()), asked.Max(v => v.Max()));
    }

    /// <summary>The dependency injection package ran one or two numbers behind until version 11.</summary>
    private static int FromRegistration(int major) => major switch
    {
        < 7 => 8,
        7 => 9,
        8 => 10,
        _ => major,
    };
}
