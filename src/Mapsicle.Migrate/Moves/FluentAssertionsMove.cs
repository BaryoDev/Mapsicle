using Mapsicle.Migrate.Projects;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Replaces FluentAssertions 8 with AwesomeAssertions 8.2.0. That release still has the FluentAssertions
/// assembly name and namespaces, and every public member of FluentAssertions 8.0.0, so no test
/// changes. AwesomeAssertions 9 renamed both. docs/moving-off-paid-libraries.md has the reasons.
/// </summary>
internal sealed class FluentAssertionsMove : LibraryMove
{
    public const string Package = "FluentAssertions";
    public const string FreePackage = "AwesomeAssertions";
    public const string FreeVersion = "8.2.0";
    private const string FreeVersion7 = "7.2.1";
    private const string JsonVersion = "8.0.0";

    /// <summary>
    /// Members the later 8.x releases added and AwesomeAssertions 8.2.0 does not have, from comparing
    /// the public members of FluentAssertions 8.12.1 with it.
    /// </summary>
    private static readonly string[] Later =
    [
        "BeAbsolute", "BeAnArray", "BeBaseOf", "BeBool", "BeEqualTo", "BeJsonSerializable", "BeLocalDate", "BeNumeric", "BeOrderedBy",
        "BeProperSubsetOf", "BeProperSupersetOf", "BeRelative", "BeString", "BeSupersetOf", "BeUtcDate", "ContainLine", "HaveFragment",
        "HaveHost", "HaveLineCount", "HaveMillisecond", "HavePath", "HavePort", "HaveQueryParameter", "HaveScheme", "NotBeAnArray",
        "NotBeBaseOf", "NotBeBool", "NotBeEqualTo", "NotBeLocalDate", "NotBeNumeric", "NotBeString", "NotBeUtcDate", "NotContainLine",
        "NotHaveFragment", "NotHaveHost", "NotHaveLineCount", "NotHaveMillisecond", "NotHavePath", "NotHavePort",
        "NotHaveQueryParameter", "NotHaveScheme", "WithoutMessage",
        "ComparingNullCollectionsAsEmpty", "ComparingNullStringsAsEmpty", "ExcludingMembersNamed", "IgnoringJsonPropertyCasing",
        "IncludingFullStringsInDifference", "WithFullDump", "WithStrictTyping", "WithStrictTypingFor", "WithoutStrictTyping",
    ];

    private static readonly LicenceCalls Licence = new(Package, ["License.Accepted"], file =>
        SourceEdit.AssignmentsTo(file, "Accepted")
            .Where(a => a.Left.ToString() is "License.Accepted" or "FluentAssertions.License.Accepted" or "global::FluentAssertions.License.Accepted"));

    private bool _all;

    /// <summary>Asked to move free versions too, and the newest one in use is 7, whose replacement is a release of its own.</summary>
    private bool _from7;

    public override string Name => "fluentassertions";
    protected override string Library => Package;

    /// <summary>MIT, from other authors, and it depends on nothing.</summary>
    protected override IReadOnlySet<string> Harmless { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "FluentAssertions.Analyzers" };

    protected override PackageMap CreateMap(MoveContext context)
    {
        _all = context.Options.All;
        _from7 = _all && !context.Workspace.Projects.Any(p => VersionsOf(context, p, Package).Any(v => v.Major >= 8));
        return new PackageMap(Library,
        [
            new(Package, new PackageTarget(FreePackage, _from7 ? FreeVersion7 : FreeVersion)),
            new(Package + ".Json", new PackageTarget(FreePackage + ".Json", _from7 ? "7.0.0" : JsonVersion)),
        ]);
    }

    protected override string? LeftAlone(string id, Version? version)
    {
        // The Json package is Apache-2.0 itself. It moves only because it brings the other one in.
        if (version is null || version.Major >= 8 || (_all && version.Major == 7))
            return null;
        return _all
            ? "this version is Apache-2.0 and free, and the free replacement starts at version 7, so moving it could change what the tests check"
            : "this version is Apache-2.0 and free, so it does not have to move";
    }

    protected override IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        var version = VersionsOf(context, project, Package).LastOrDefault();
        if (version is not null && version.Major < (_from7 ? 7 : 8))
            yield return $"{Package} {version} is free, but another project in this codebase is on a later version that moves. Two versions cannot stay side by side after the move, so put them on one version first.";
        foreach (var blocker in Licence.Blockers(context, project))
            yield return blocker;
        var sites = NewMembers.Find(context, project, Later, IsAssertion).ToList();
        if (sites.Count > 0)
            yield return $"it uses assertions that {FreePackage} {FreeVersion} does not have: {Sites(sites)}. {FreePackage} 9 may have them, under the namespace {FreePackage}.";
    }

    protected override void MoveSources(MoveContext context, IReadOnlySet<Project> projects) => Licence.Remove(context, projects);

    /// <summary>The name follows a Should() in the same chain, or sits in the options of an equivalency check.</summary>
    private static bool IsAssertion(SimpleNameSyntax name)
    {
        if (name.Parent is not MemberAccessExpressionSyntax access || access.Name != name)
            return false;
        return access.Expression.DescendantNodesAndSelf().Any(n => SourceEdit.CalledName(n) == "Should")
            || SourceEdit.EnclosingCalls(name).Any(c => c is "BeEquivalentTo" or "NotBeEquivalentTo" or "ContainEquivalentOf" or "AllBeEquivalentTo" or "AssertEquivalencyUsing");
    }
}
