using Mapsicle.Migrate.Projects;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Puts MediatR back on its last Apache-2.0 release. It is the same library, so handlers, pipelines
/// and registration keep their code. docs/moving-off-paid-libraries.md has the reasons.
/// </summary>
internal sealed class MediatRMove : LibraryMove
{
    public const string Package = "MediatR";
    public const string FreeVersion = "12.5.0";

    private static readonly LicenceCalls Licence = new(Package, ["LicenseKey"], file =>
        SourceEdit.AssignmentsTo(file, "LicenseKey").Concat(SourceEdit.AssignmentsTo(file, "LicenseKeyFactory"))
            .Where(a => SourceEdit.EnclosingCalls(a).Any(c => c is "AddMediatR" or "MediatRServiceConfiguration") || a.Left.ToString() is "Mediator.LicenseKey" or "MediatR.Mediator.LicenseKey"));

    public override string Name => "mediatr";
    protected override string Library => Package;

    /// <summary>The marker interfaces, from the same authors. It is Apache-2.0 in every version and depends on nothing.</summary>
    protected override IReadOnlySet<string> Harmless { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MediatR.Contracts" };

    protected override PackageMap CreateMap(MoveContext context)
        => new(Library, [new(Package, new PackageTarget(Package, FreeVersion))], IsCharged);

    private static bool IsCharged(Version version) => version.Major >= 13;

    protected override string? LeftAlone(string id, Version? version)
        => version is not null && !IsCharged(version) ? "this version is Apache-2.0 and free, so it does not have to move" : null;

    protected override bool Obstructs(string id, Version? minimum) => minimum is not null && IsCharged(minimum);

    protected override IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        foreach (var blocker in Licence.Blockers(context, project))
            yield return blocker;
        var sites = NewMembers.Find(context, project, ["OpenBehaviorClosingStrategy", "MediatRServiceCollectionExtensions"], _ => true).ToList();
        if (sites.Count > 0)
            yield return $"it uses members that {Package} {FreeVersion} does not have: {Sites(sites)}";
    }

    protected override void MoveSources(MoveContext context, IReadOnlySet<Project> projects) => Licence.Remove(context, projects);
}
