using Mapsicle.Migrate.Moves;
using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Mapsicle.Migrate.Text;
using Mapsicle.Migrate.Verification;

namespace Mapsicle.Migrate;

/// <summary>One run of the command, from reading the files to the exit code.</summary>
internal sealed class Migration(Options options, TextWriter output, string? packagesFolder = null)
{
    // Made for each run, since a move keeps what it learned about the codebase it is working on.
    private readonly ILibraryMove[] _moves = [new AutoMapperMove(), new MediatRMove(), new MassTransitMove(), new FluentAssertionsMove(), new EpplusMove()];

    public async Task<int> RunAsync()
    {
        var workspace = Workspace.Open(options.Target);
        var report = new MigrationReport
        {
            ToolVersion = Destinations.DefaultDropInVersion,
            Target = options.Target,
            DryRun = options.DryRun,
        };

        if (!options.DryRun && !options.AllowDirty && await GitTree.ProblemAsync(workspace.Root) is { } problem)
        {
            report.Outcome = $"Nothing was changed: {problem} Commit or stash first, or pass --allow-dirty.";
            return Finish(report, ExitCodes.DirtyTree);
        }

        using var packages = new PackageGraph(options.Offline, packagesFolder, options.Source, workspace.Projects.SelectMany(PackageGraph.PackageFolders).Distinct());
        var context = new MoveContext(workspace, packages, report, options)
        {
            CheckedInFiles = [.. workspace.OtherFiles.Select(workspace.Relative), .. await GitTree.FilesAsync(workspace.Root)],
        };
        foreach (var move in _moves.Where(m => options.Only.Contains(m.Name)))
            await move.PlanAsync(context);
        context.ReportUnread();
        await KeptDependencies.AddAsync(context);
        if (await packages.FeedProblemAsync() is { } feedProblem)
            report.Add("packages", FindingKind.Note, "--source", $"{feedProblem}, so package dependencies were read from nuget.org only");

        var changed = new List<TextFile>();
        foreach (var file in workspace.Files.Where(f => !f.Edits.IsEmpty))
            Take(file.File, file.Edits);
        foreach (var file in context.Sources.Changed)
            Take(file.File, file.Edits);
        changed.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        report.ChangedFiles.AddRange(changed.Select(f => workspace.Relative(f.Path)));

        if (options.DryRun)
        {
            foreach (var file in changed)
                output.Write(UnifiedDiff.Create(workspace.Relative(file.Path), file.OriginalText, file.Text));
            report.Outcome = $"Dry run: {changed.Count} file{Plural(changed.Count)} would change, and nothing was written.";
            return Finish(report, report.Refused ? ExitCodes.Refused : ExitCodes.Done);
        }

        if (options.NoVerify || changed.Count == 0)
        {
            Save(changed);
            report.Applied = true;
            report.Outcome = Summary(report, changed.Count);
            return Finish(report, report.Refused ? ExitCodes.Refused : ExitCodes.Done);
        }
        return await MoveAndVerifyAsync(workspace, context, changed, report);

        void Take(TextFile file, EditList edits)
        {
            file.Replace(edits.Apply(file.OriginalText));
            if (file.Changed)
                changed.Add(file);
        }
    }

    private async Task<int> MoveAndVerifyAsync(Workspace workspace, MoveContext context, List<TextFile> changed, MigrationReport report)
    {
        var files = changed.Select(f => f.Path).ToHashSet(Workspace.PathComparer);
        var affected = workspace.Projects
            .Where(p => p.Files.Any(f => files.Contains(f.Path)) || context.Sources.PathsOf(p).Any(files.Contains))
            .ToHashSet();
        var verifier = new Verifier(workspace, affected, options.Source, output);
        if (!verifier.HasTests)
        {
            report.Outcome = "Nothing was changed: no test project reaches the code that would move, so nothing could show that it still behaves the same. Pass --no-verify to move it without that check.";
            return Finish(report, ExitCodes.NoBaseline);
        }

        output.WriteLine("Running the tests before the move");
        var before = await verifier.RunAsync(afterMove: false);
        if (before.Tests.Passed == 0)
        {
            report.Outcome = $"Nothing was changed: no test passed before the move, so there is nothing to compare with. {Failures(before)}";
            return Finish(report, ExitCodes.NoBaseline);
        }
        foreach (var (project, reason) in before.Failures)
            report.Add("tests", FindingKind.Note, project, $"did not build or finish before the move, so the move is not checked there: {reason}");
        foreach (var project in before.WithoutNames)
            report.Add("tests", FindingKind.Note, project, "its test runner writes no trx file, so its tests are compared as one result and not by name");

        var lockFiles = workspace.OtherFiles.Where(f => Path.GetFileName(f) == "packages.lock.json").Select(TextFile.Load).ToList();
        Save(changed);
        report.Applied = true;
        output.WriteLine("Running the tests after the move");
        var after = await verifier.RunAsync(afterMove: true);
        var restored = Workspace.Open(options.Target);
        NoteOtherVersions(context, restored, report);
        await Leftovers.CheckAsync(context, restored);

        var again = new SecondLook(verifier, before, after);
        if (again.Needed)
        {
            output.WriteLine("Something went wrong after the move. Running it again, to see whether it always does");
            await again.RepeatAfterTheMoveAsync();
        }
        if (again.Needed)
        {
            output.WriteLine("Running it once more without the move");
            var written = lockFiles.Select(f => TextFile.Load(f.Path)).ToList();
            foreach (var file in changed.Concat(lockFiles))
                file.Restore();
            try
            {
                await again.RepeatWithoutTheMoveAsync();
            }
            finally
            {
                Save(changed);
                foreach (var file in written)
                    file.Restore();
            }
        }
        var tests = again.Report();
        if (tests is { Unchanged: true, Compared: 0 })
        {
            foreach (var file in changed.Concat(lockFiles))
                file.Restore();
            report.Applied = false;
            report.Outcome = $"Nothing was changed: no test that passed before the move passes a second time without it, so there is nothing to compare with. {string.Join(" ", again.BuildOnce.Select(f => $"{f.Key} does not build a second time without the move either: {f.Value}."))}";
            return Finish(report, ExitCodes.NoBaseline);
        }
        report.Verification = tests;
        foreach (var (project, reason) in again.BuildOnce)
            report.Add("tests", FindingKind.Note, project, $"does not build a second time without the move either, so the move is not checked there: {reason}");
        if (tests.Unchanged)
        {
            report.Outcome = $"{Summary(report, changed.Count)} {Passed(tests)} Code your tests do not reach is not checked.";
            return Finish(report, report.Refused ? ExitCodes.Refused : ExitCodes.Done);
        }

        var what = tests.Broken.Count > 0
            ? $"{tests.Broken.Count} test{Plural(tests.Broken.Count)} that passed before the move {(tests.Broken.Count == 1 ? "does" : "do")} not pass after it"
            : "the code does not build after the move";
        if (options.RollbackOnFailure)
        {
            foreach (var file in changed.Concat(lockFiles))
                file.Restore();
            tests.RolledBack = true;
            report.Applied = false;
            report.Outcome = $"Put back: {what}. Every file is as it was.";
        }
        else
        {
            report.Outcome = $"Behaviour changed: {what}. The changes are still in place. Undo them with git, or run again with --rollback-on-failure.";
        }
        return Finish(report, ExitCodes.BehaviourChanged);
    }

    /// <summary>
    /// A restore takes the next version up when the one asked for is missing, or when another package
    /// needs more. The tests then ran on a version the changed files do not name.
    /// </summary>
    private void NoteOtherVersions(MoveContext context, Workspace after, MigrationReport report)
    {
        var restored = after.Projects.ToDictionary(p => p.Name);
        var used = context.Replacements.Where(r => r.New is { Version: var v } && !v.Contains('*') && !v.Contains('[') && !v.Contains('('))
            .Select(r => (r.Library, r.Project.Name, New: r.New!, Resolved: restored.TryGetValue(r.Project.Name, out var p) ? PackageGraph.ResolvedVersion(p, r.New!.Id) : null))
            .Where(r => r.Resolved is not null && !r.Resolved.Equals(r.New.Version, StringComparison.OrdinalIgnoreCase)).Distinct();
        foreach (var (library, project, target, resolved) in used)
            report.Add(library, FindingKind.Note, project, $"{target.Id} {target.Version} was asked for and the restore used {resolved}, so the tests ran on that one");
    }

    private static string Passed(VerificationReport tests)
    {
        var also = tests.AlsoWithoutTheMove.Count;
        return $"Every test that passed before the move passes after it ({tests.Compared} of {tests.Compared})"
            + (tests.Unsteady.Count == 0 ? "" : $", {tests.Unsteady.Count} of them only when it was run again")
            + (also == 0 ? "." : $", except {also} that {(also == 1 ? "does" : "do")} not pass a second time without the move either.");
    }

    private static string Failures(VerifierRun run)
        => string.Join(" ", run.Failures.Select(f => $"{f.Key}: {f.Value}."));

    private static void Save(List<TextFile> files)
    {
        var written = new List<TextFile>();
        try
        {
            foreach (var file in files)
            {
                written.Add(file);
                file.Save();
            }
        }
        catch
        {
            foreach (var file in written)
                file.Restore();
            throw;
        }
    }

    private static string Summary(MigrationReport report, int changed)
    {
        var refused = report.Findings.Count(f => f.Kind == FindingKind.Refused);
        if (refused > 0)
        {
            return changed == 0
                ? $"Nothing was changed: {refused} refusal{Plural(refused)}, listed below."
                : $"Partly moved: {changed} file{Plural(changed)} changed, and {refused} refusal{Plural(refused)} listed below.";
        }
        return changed == 0 ? "Nothing to move." : $"Moved: {changed} file{Plural(changed)} changed.";
    }

    private static string Plural(int count) => count == 1 ? "" : "s";

    private int Finish(MigrationReport report, int exitCode)
    {
        report.ExitCode = exitCode;
        foreach (var path in options.Reports)
            ReportWriter.Write(report, path);
        output.WriteLine(ReportWriter.Markdown(report));
        return exitCode;
    }
}
