using Mapsicle.Migrate.Verification;

namespace Mapsicle.Migrate.Tests;

/// <summary>What counts as a test that broke. Too strict cries wolf, too loose hides the one thing the command is for.</summary>
public class TestComparisonTests
{
    private static TestRun Run(params (string Method, string Name, TestOutcome Outcome)[] results)
    {
        var run = new TestRun();
        foreach (var (method, name, outcome) in results)
            run.Add(new TestKey("P", method, name), outcome);
        return run;
    }

    [Fact]
    public void ATestThatNowFailsIsSkippedOrIsMissingIsBroken()
    {
        var before = Run(("A", "A", TestOutcome.Passed), ("B", "B", TestOutcome.Passed), ("C", "C", TestOutcome.Passed), ("D", "D", TestOutcome.Passed));
        var after = Run(("A", "A", TestOutcome.Failed), ("B", "B", TestOutcome.Skipped), ("D", "D", TestOutcome.Passed));

        var report = TestComparison.Compare(before, after);

        Assert.Equal([("A", "failed"), ("B", "skipped"), ("C", "missing")], report.Broken.Select(b => (b.Test, b.After)));
        Assert.False(report.Unchanged);
    }

    [Fact]
    public void ATestThatFailedBeforeIsNotHeldAgainstTheMove()
    {
        var report = TestComparison.Compare(
            Run(("A", "A", TestOutcome.Failed), ("B", "B", TestOutcome.Failed)),
            Run(("A", "A", TestOutcome.Failed), ("B", "B", TestOutcome.Passed)));

        Assert.True(report.Unchanged);
        Assert.Equal("B", Assert.Single(report.Fixed).Test);
    }

    [Fact]
    public void ANameThatHoldsAChangingValueIsMatchedByItsMethod()
    {
        var before = Run(("M", "M(at: 10:00:01)", TestOutcome.Passed), ("M", "M(at: 10:00:02)", TestOutcome.Passed));

        Assert.True(TestComparison.Compare(before, Run(("M", "M(at: 10:05:01)", TestOutcome.Passed), ("M", "M(at: 10:05:02)", TestOutcome.Passed))).Unchanged);
        Assert.False(TestComparison.Compare(before, Run(("M", "M(at: 10:05:01)", TestOutcome.Passed), ("M", "M(at: 10:05:02)", TestOutcome.Failed))).Unchanged);
        Assert.False(TestComparison.Compare(before, Run(("M", "M(at: 10:05:01)", TestOutcome.Passed))).Unchanged);
    }

    [Fact]
    public void ACaseThatRanTwiceAndNowRunsOnceIsBroken()
    {
        var before = Run(("M", "M", TestOutcome.Passed), ("M", "M", TestOutcome.Passed));

        Assert.False(TestComparison.Compare(before, Run(("M", "M", TestOutcome.Passed))).Unchanged);
        Assert.True(TestComparison.Compare(before, before).Unchanged);
    }

    [Fact]
    public void ABuildFailureIsNeverUnchanged()
        => Assert.False(TestComparison.Compare(new TestRun(), new TestRun(), "does not build").Unchanged);
}
