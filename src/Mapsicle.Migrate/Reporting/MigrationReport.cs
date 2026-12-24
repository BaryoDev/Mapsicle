using System.Text.Json.Serialization;

namespace Mapsicle.Migrate.Reporting;

[JsonConverter(typeof(JsonStringEnumConverter<FindingKind>))]
internal enum FindingKind
{
    /// <summary>Changed by the tool.</summary>
    Moved,

    /// <summary>Should have moved and did not. Makes the command exit with the refused code.</summary>
    Refused,

    /// <summary>Found, and does not need to move.</summary>
    LeftAlone,

    /// <summary>Changed or kept, and worth a person's look.</summary>
    Note,
}

internal sealed record Finding(string Library, FindingKind Kind, string Where, string What);

internal sealed record TestDifference(string Project, string Test, string Before, string After);

internal sealed record VerificationReport
{
    public required bool Built { get; init; }
    public string? Problem { get; init; }
    public required int PassedBefore { get; init; }
    public required int FailedBefore { get; init; }
    public required int PassedAfter { get; init; }
    public required int FailedAfter { get; init; }

    /// <summary>Of the tests that passed before, the ones that would pass a second time without the move, as far as is known.</summary>
    public int Compared { get; init; }
    public required IReadOnlyList<TestDifference> Broken { get; init; }

    /// <summary>Failed after the move and then passed each time it was run again.</summary>
    public IReadOnlyList<TestDifference> Unsteady { get; init; } = [];

    /// <summary>Did not pass after the move, and did not pass a second time without it either.</summary>
    public IReadOnlyList<TestDifference> AlsoWithoutTheMove { get; init; } = [];
    public required IReadOnlyList<TestDifference> Fixed { get; init; }
    public required IReadOnlyList<TestDifference> Added { get; init; }
    public bool RolledBack { get; set; }

    public bool Unchanged => Built && Problem is null && Broken.Count == 0;
}

internal sealed class MigrationReport
{
    public required string ToolVersion { get; init; }
    public required string Target { get; init; }
    public required bool DryRun { get; init; }
    public string Outcome { get; set; } = "";
    public int ExitCode { get; set; }

    /// <summary>Whether the changes are in the files now. False for a dry run, a stop before the move and a rollback.</summary>
    public bool Applied { get; set; }
    public List<Finding> Findings { get; } = [];
    public List<string> ChangedFiles { get; } = [];

    /// <summary>Null when the tests were not run, which the text report says out loud.</summary>
    public VerificationReport? Verification { get; set; }

    public void Add(string library, FindingKind kind, string where, string what)
    {
        var finding = new Finding(library, kind, where, what);
        if (!Findings.Contains(finding))
            Findings.Add(finding);
    }

    public bool Refused => Findings.Any(f => f.Kind == FindingKind.Refused);
}
