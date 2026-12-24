using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mapsicle.Migrate.Verification;

namespace Mapsicle.Migrate.Reporting;

internal static class ReportWriter
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Write(MigrationReport report, string path)
    {
        var text = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? JsonSerializer.Serialize(report, Json) + "\n"
            : Markdown(report);
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder)
            Directory.CreateDirectory(folder);
        File.WriteAllText(path, text);
    }

    public static string Markdown(MigrationReport report)
    {
        var text = new StringBuilder();
        text.Append("# Migration report\n\n");
        text.Append(report.Outcome).Append("\n\n");
        text.Append($"- Target: `{report.Target}`\n- Tool: mapsicle-migrate {report.ToolVersion}\n- Exit code: {report.ExitCode}\n");

        Section("Refused", FindingKind.Refused, "These were not moved. Each line says why.");
        Section(report.Applied ? "Moved" : "Would move", FindingKind.Moved, report.Applied ? null : "None of this is in the files now.");
        Section("Left alone", FindingKind.LeftAlone, null);
        Section("Worth a look", FindingKind.Note, null);

        text.Append("\n## Tests\n\n");
        if (report.Verification is not { } tests)
        {
            text.Append("Not compared by this command, so nothing here says that behaviour is unchanged.\n");
            return text.ToString();
        }
        if (tests.Problem is not null)
            text.Append(tests.Problem).Append("\n\n");
        text.Append("| | Passed | Failed |\n| :-- | --: | --: |\n");
        text.Append($"| Before | {tests.PassedBefore} | {tests.FailedBefore} |\n");
        text.Append($"| After | {tests.PassedAfter} | {tests.FailedAfter} |\n");
        Tests("Passed before and does not pass now", tests.Broken);
        Tests($"Failed after the move, then passed {SecondLook.Repeats} times in a row", tests.Unsteady);
        Tests("Does not pass a second time without the move either", tests.AlsoWithoutTheMove);
        Tests("Did not pass before and passes now", tests.Fixed);
        Tests("Not there before", tests.Added);
        return text.ToString();

        void Section(string title, FindingKind kind, string? intro)
        {
            var findings = report.Findings.Where(f => f.Kind == kind).ToList();
            if (findings.Count == 0)
                return;
            text.Append($"\n## {title}\n\n");
            if (intro is not null)
                text.Append(intro).Append("\n\n");
            foreach (var finding in findings)
                text.Append($"- **{finding.Library}**, `{finding.Where}`: {finding.What}\n");
        }

        void Tests(string title, IReadOnlyList<TestDifference> differences)
        {
            if (differences.Count == 0)
                return;
            text.Append($"\n### {title}\n\n");
            foreach (var difference in differences)
                text.Append($"- `{difference.Test}` in `{difference.Project}`: {difference.Before}, then {difference.After}\n");
        }
    }
}
