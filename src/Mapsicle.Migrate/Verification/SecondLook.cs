using System.Text.RegularExpressions;
using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Verification;

/// <summary>
/// Repeats what went wrong after the move. A test that fails now and then, or a project that only
/// builds once, was put down to the move without this.
/// </summary>
internal sealed partial class SecondLook(Verifier verifier, VerifierRun before, VerifierRun after)
{
    /// <summary>How often in a row something has to go well before its one failure is not held against the move.</summary>
    public const int Repeats = 3;

    private readonly List<Trouble> _open = Troubles(before, after);
    private readonly HashSet<Trouble> _unsteady = [];
    private readonly HashSet<Trouble> _alsoWithout = [];

    public bool Needed => _open.Count > 0;

    /// <summary>The projects that do not build a second time without the move either, and why.</summary>
    public Dictionary<string, string> BuildOnce { get; } = [];

    public async Task RepeatAfterTheMoveAsync()
    {
        var passing = _open.ToHashSet();
        for (var i = 0; i < Repeats && passing.Count > 0; i++)
        {
            var again = Troubles(before, await verifier.RunAsync(afterMove: true, passing.Select(t => t.Project).ToHashSet()));
            passing.RemoveWhere(t => again.Any(a => a.Project == t.Project && (a == t || a.Test is null || t.Test is null)));
        }
        _unsteady.UnionWith(passing);
        _open.RemoveAll(passing.Contains);
    }

    public async Task RepeatWithoutTheMoveAsync()
    {
        var run = await verifier.RunAsync(afterMove: false, _open.Select(t => t.Project).ToHashSet());
        var without = Troubles(before, run);
        foreach (var trouble in _open.Where(without.Contains).ToList())
        {
            if (trouble.Test is null)
            {
                // An error that only the move brings stays an error of the move.
                if (!Codes(after.Failures[trouble.Project]).IsSubsetOf(Codes(run.Failures[trouble.Project])))
                    continue;
                BuildOnce[trouble.Project] = run.Failures[trouble.Project];
            }
            _alsoWithout.Add(trouble);
            _open.Remove(trouble);
        }
    }

    public VerificationReport Report()
    {
        var problems = _open.Where(t => t.Test is null).Select(t => $"{t.Project} does not build or finish after the move: {after.Failures[t.Project]}.").ToList();
        var all = TestComparison.Compare(before.Tests, after.Tests, problems.Count == 0 ? null : string.Join("\n\n", problems));
        var broken = all.Broken.Where(d => !BuildOnce.ContainsKey(VerifierRun.ProjectOf(d.Project))).ToLookup(d => Of(d, _unsteady) ? 1 : Of(d, _alsoWithout) ? 2 : 0);
        var without = broken[2].Select(d => (d.Project, d.Test)).ToHashSet();
        var compared = before.Tests.Results.Where(r => r.Value.Outcome == TestOutcome.Passed && !without.Contains((r.Key.Project, r.Key.Name))
            && !BuildOnce.ContainsKey(VerifierRun.ProjectOf(r.Key.Project))).Sum(r => r.Value.Count);
        return all with { Compared = compared, Broken = [.. broken[0]], Unsteady = [.. broken[1]], AlsoWithoutTheMove = [.. broken[2]] };

        static bool Of(TestDifference test, HashSet<Trouble> known)
        {
            var project = VerifierRun.ProjectOf(test.Project);
            return known.Contains(new Trouble(project, $"{test.Project}: {test.Test}")) || known.Contains(new Trouble(project, null));
        }
    }

    /// <summary>A project that failed as a whole is one trouble. The tests it then misses are not counted on top.</summary>
    private static List<Trouble> Troubles(VerifierRun before, VerifierRun run)
    {
        var failures = run.Failures.Keys.Where(p => !before.Failures.ContainsKey(p)).ToHashSet();
        return [.. failures.Select(p => new Trouble(p, null)),
            .. TestComparison.Compare(before.Tests, run.Tests).Broken.Select(d => new Trouble(VerifierRun.ProjectOf(d.Project), $"{d.Project}: {d.Test}"))
                .Where(t => !failures.Contains(t.Project)).Distinct()];
    }

    private static HashSet<string> Codes(string errors) => [.. ErrorCode().Matches(errors).Select(m => m.Value)];

    [GeneratedRegex(@"\b(CS|FS|BC|MSB|NU|NETSDK|CA|IDE|SA|S)\d+\b")]
    private static partial Regex ErrorCode();

    /// <summary>One test, or the whole project when it did not build or finish.</summary>
    private sealed record Trouble(string Project, string? Test);
}
