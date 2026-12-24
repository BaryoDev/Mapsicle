using Mapsicle.Migrate.Moves;
using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate;

/// <summary>One run of the command, from reading the files to the exit code.</summary>
internal sealed class Migration(Options options, TextWriter output, string? packagesFolder = null)
{
    private static readonly ILibraryMove[] Moves = [new AutoMapperMove()];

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

        using var packages = new PackageGraph(options.Offline, packagesFolder, localFeed: options.Source);
        var context = new MoveContext(workspace, packages, report, options);
        foreach (var move in Moves.Where(m => options.Only.Contains(m.Name)))
            await move.PlanAsync(context);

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

        Save(changed);
        report.Outcome = Summary(report, changed.Count);
        return Finish(report, report.Refused ? ExitCodes.Refused : ExitCodes.Done);

        void Take(TextFile file, EditList edits)
        {
            file.Replace(edits.Apply(file.OriginalText));
            if (file.Changed)
                changed.Add(file);
        }
    }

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
