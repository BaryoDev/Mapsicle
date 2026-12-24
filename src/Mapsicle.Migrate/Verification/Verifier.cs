using System.Text.RegularExpressions;
using Mapsicle.Migrate.Projects;

namespace Mapsicle.Migrate.Verification;

/// <summary>Builds the affected projects and runs the codebase's own tests, the same way before and after.</summary>
internal sealed partial class Verifier(Workspace workspace, IReadOnlySet<Project> affected, string? source, TextWriter output)
{
    private readonly List<Project> _tests = [.. workspace.Projects.Where(p => p.IsTestProject && p.Closure().Overlaps(affected))];

    /// <summary>The affected projects, and the ones that use them, that no test project builds on its way.</summary>
    private readonly List<Project> _builds = Untested(workspace, affected);

    public bool HasTests => _tests.Count > 0;

    public async Task<VerifierRun> RunAsync(bool afterMove, IReadOnlySet<string>? only = null)
    {
        var run = new VerifierRun();
        var builds = _builds.Where(p => only?.Contains(p.Name) != false).ToList();
        for (var i = 0; i < builds.Count; i++)
        {
            var project = builds[i];
            output.WriteLine($"Building {project.Name}{(builds.Count > 1 ? $" ({i + 1} of {builds.Count})" : "")}");
            var result = await DotnetAsync(project, ["build", project.Path, "--nologo", .. Restore(afterMove, project)]);
            if (result.ExitCode != 0)
                run.Failures[project.Name] = Errors(result.Output);
        }
        foreach (var project in _tests.Where(p => only?.Contains(p.Name) != false))
        {
            output.WriteLine($"Testing {project.Name}");
            await TestAsync(project, run, afterMove);
        }
        return run;
    }

    private static List<Project> Untested(Workspace workspace, IReadOnlySet<Project> affected)
    {
        var tested = workspace.Projects.Where(p => p.IsTestProject).SelectMany(p => p.Closure()).ToHashSet();
        var closures = workspace.Projects.Where(p => !tested.Contains(p)).ToDictionary(p => p, p => p.Closure());
        var users = closures.Where(c => c.Value.Overlaps(affected)).Select(c => c.Key).ToList();
        return [.. users.Where(p => !users.Any(other => other != p && closures[other].Contains(p)))];
    }

    private async Task TestAsync(Project project, VerifierRun run, bool afterMove)
    {
        var folder = Directory.CreateTempSubdirectory("mapsicle-migrate-").FullName;
        try
        {
            var result = await DotnetAsync(project,
                ["test", project.Path, "--nologo", "--logger", "trx;LogFilePrefix=run", "--results-directory", folder, .. Restore(afterMove, project)]);
            var files = Directory.EnumerateFiles(folder, "*.trx", SearchOption.AllDirectories).ToList();
            if (files.Count == 0)
            {
                if (BuildFailed().IsMatch(result.Output))
                {
                    run.Failures[project.Name] = Errors(result.Output);
                    return;
                }
                // A shared file can make a library look like a test project. It has nothing to report.
                if (result.ExitCode == 0 && !RanTests().IsMatch(result.Output))
                    return;
                // A runner that writes no trx file still says through its exit code whether every test passed.
                run.Tests.Add(new TestKey(project.Name, "", "(all tests of this project, read from the exit code)"),
                    result.ExitCode == 0 ? TestOutcome.Passed : TestOutcome.Failed);
                run.WithoutNames.Add(project.Name);
                return;
            }
            foreach (var file in files)
            {
                if (!run.Tests.ReadTrx(project.Name, file))
                    run.Failures[project.Name] = "the test results could not be read";
            }
            // One framework of several can fail to build or crash while the others report.
            if (result.ExitCode != 0 && run.Tests.Results.Where(r => r.Key.Project.StartsWith(project.Name, StringComparison.Ordinal)).All(r => r.Value.Outcome != TestOutcome.Failed))
                run.Failures[project.Name] = Errors(result.Output);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private IEnumerable<string> Restore(bool afterMove, Project project)
    {
        if (!afterMove)
            yield break;
        // Added to the sources in nuget.config. The --source option would replace them.
        if (source is not null)
            yield return $"-p:RestoreAdditionalProjectSources={source}";
        // A lock file names the old package, so it is written again.
        if (project.Closure().Any(p => File.Exists(Path.Combine(p.File.Directory, "packages.lock.json"))))
        {
            yield return "-p:RestoreForceEvaluate=true";
            yield return "-p:RestoreLockedMode=false";
        }
    }

    private static Task<ProcessResult> DotnetAsync(Project project, IEnumerable<string> arguments)
        => ProcessRunner.RunAsync("dotnet", arguments, project.File.Directory);

    private static string Errors(string text)
    {
        var errors = text.Split('\n').Select(l => l.Trim()).Where(l => ErrorLine().IsMatch(l))
            .Select(l => ProjectSuffix().Replace(l, "")).Distinct().ToList();
        if (errors.Count == 0)
            errors = [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).TakeLast(5)];
        return string.Join("; ", errors.Take(10)) + (errors.Count > 10 ? $"; and {errors.Count - 10} more" : "");
    }

    [GeneratedRegex(@"error (CS|FS|BC|MSB|NU|NETSDK|CA|IDE|SA|S)\w*\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorLine();

    [GeneratedRegex(@"error (CS|FS|BC|MSB|NU|NETSDK)\d+|Build FAILED")]
    private static partial Regex BuildFailed();

    [GeneratedRegex(@"Test run for |Test run summary|Passed!|Tests? succeeded", RegexOptions.IgnoreCase)]
    private static partial Regex RanTests();

    [GeneratedRegex(@"\s*\[[^\[\]]+proj(::[^\]]*)?\]$")]
    private static partial Regex ProjectSuffix();
}

internal sealed class VerifierRun
{
    public TestRun Tests { get; } = new();

    /// <summary>The projects that did not build or did not finish, and why.</summary>
    public Dictionary<string, string> Failures { get; } = [];

    /// <summary>The project a test key names, which has the framework behind it when the results tell it.</summary>
    public static string ProjectOf(string where) => where.EndsWith(')') && where.LastIndexOf(" (", StringComparison.Ordinal) is > 0 and var at ? where[..at] : where;

    /// <summary>The projects whose tests could only be read as one result.</summary>
    public List<string> WithoutNames { get; } = [];
}
