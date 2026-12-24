using Mapsicle.Migrate.Reporting;

namespace Mapsicle.Migrate.Verification;

internal static class TestComparison
{
    public static VerificationReport Compare(TestRun before, TestRun after, string? problem = null)
    {
        var broken = new List<TestDifference>();
        var repaired = new List<TestDifference>();
        var added = new List<TestDifference>();
        // Counted per method, for the names that hold a date or a random value and so change on every run.
        var passedByMethod = after.Results.GroupBy(r => (r.Key.Project, r.Key.Method))
            .ToDictionary(g => g.Key, g => g.All(r => r.Value.Outcome == TestOutcome.Passed) ? g.Sum(r => r.Value.Count) : 0);
        var beforeByMethod = before.Results.GroupBy(r => (r.Key.Project, r.Key.Method))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Value.Count));

        foreach (var (key, was) in before.Results.OrderBy(r => r.Key.Project).ThenBy(r => r.Key.Name))
        {
            var found = after.Results.TryGetValue(key, out var now);
            if (was.Outcome != TestOutcome.Passed)
            {
                if (now?.Outcome == TestOutcome.Passed)
                    repaired.Add(new TestDifference(key.Project, key.Name, Text(was), Text(now)));
                continue;
            }
            if (found && now!.Outcome == TestOutcome.Passed && now.Count >= was.Count)
                continue;
            var method = (key.Project, key.Method);
            if (!found && passedByMethod.GetValueOrDefault(method) >= beforeByMethod[method])
                continue;
            broken.Add(new TestDifference(key.Project, key.Name, Text(was), found ? Text(now!) : "missing"));
        }
        foreach (var (key, now) in after.Results.OrderBy(r => r.Key.Project).ThenBy(r => r.Key.Name))
        {
            if (!before.Results.ContainsKey(key) && !beforeByMethod.ContainsKey((key.Project, key.Method)))
                added.Add(new TestDifference(key.Project, key.Name, "missing", Text(now)));
        }
        return new VerificationReport
        {
            Built = problem is null,
            Problem = problem,
            PassedBefore = before.Passed,
            FailedBefore = before.Failed,
            PassedAfter = after.Passed,
            FailedAfter = after.Failed,
            Broken = broken,
            Fixed = repaired,
            Added = added,
        };
    }

    private static string Text(TestResult result)
    {
        var outcome = result.Outcome.ToString().ToLowerInvariant();
        return result.Count == 1 ? outcome : $"{outcome} ({result.Count} runs)";
    }
}
