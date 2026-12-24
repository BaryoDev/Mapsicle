using System.Diagnostics;

namespace Mapsicle.Migrate.Tests;

public sealed class ProcessRunnerTests
{
    /// <summary>
    /// A build leaves a worker behind that keeps the output open. Reading that output to its end hung
    /// the command for as long as the worker lived, with the build long finished.
    /// </summary>
    [Fact]
    public async Task ACommandIsOverWhenItExitsAndNotWhenItsLeftoversDo()
    {
        if (OperatingSystem.IsWindows())
            return;
        var clock = Stopwatch.StartNew();

        var result = await ProcessRunner.RunAsync("sh", ["-c", "sleep 60 & echo said; exit 3"], Path.GetTempPath());

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed}");
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("said", result.Output.Trim());
    }

    [Fact]
    public async Task ACommandThatTakesTooLongIsStoppedAndSaidSo()
    {
        if (OperatingSystem.IsWindows())
            return;

        var result = await ProcessRunner.RunAsync("sh", ["-c", "echo said; sleep 60"], Path.GetTempPath(), TimeSpan.FromSeconds(1));

        Assert.Equal(-1, result.ExitCode);
        Assert.Contains("said", result.Output);
        Assert.Contains("Stopped after", result.Output);
    }
}
