using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Moves;

/// <summary>Replaces AutoMapper with the drop-in, which keeps the namespaces and type names.</summary>
internal sealed class AutoMapperMove : LibraryMove
{
    public override string Name => "automapper";
    protected override string Library => "AutoMapper";
    protected override bool MovesWithoutVersion => true;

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
        => Oldest(context, project) switch
        {
            < 9 => RemovedApi.Before9(context, project).Concat(EarlierAutoMapper.Blockers(context, project)),
            < 11 => EarlierAutoMapper.Blockers(context, project),
            >= 15 => AutoMapperPaidShape.Licence.Blockers(context, project),
            _ => [],
        };

    protected override void MoveSources(MoveContext context, IReadOnlySet<Project> moving)
    {
        AssemblyNameStrings.Rewrite(context, moving);
        var versions = moving.ToDictionary(p => p, p => Oldest(context, p));
        // A project can call the library it only gets through a reference, so the whole group is read.
        if (versions.Values.Any(v => v >= 15))
            AutoMapperPaidShape.Rewrite(context, moving);
        EarlierAutoMapper.Rewrite(context, moving.Where(p => versions[p] < 11).ToHashSet());
        foreach (var project in moving.Where(p => versions[p] < 9))
        {
            context.Report.Add(Library, FindingKind.Note, project.Name,
                "version 8 and earlier made a map for a pair nobody configured. Version 9 stopped, and the drop-in does the same, so a pair without a CreateMap now throws. Check code your tests do not reach.");
        }
    }

    /// <summary>
    /// The lowest major version the project compiles against, its own or one a referenced project
    /// brings. The dependency injection package ran one or two numbers behind until version 11.
    /// </summary>
    private static int? Oldest(MoveContext context, Project project)
        => project.Closure().SelectMany(p => new[]
        {
            LowestVersion(context, p, "AutoMapper")?.Major,
            LowestVersion(context, p, "AutoMapper.Extensions.Microsoft.DependencyInjection")?.Major switch
            {
                < 7 => 8,
                7 => 9,
                8 => 10,
                var major => major,
            },
        }).Min();
}
