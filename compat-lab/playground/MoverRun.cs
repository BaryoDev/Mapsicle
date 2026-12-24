#if MIGRATE
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace Mapsicle.Playground;

/// <summary>
/// Runs the migration command itself, in a folder of the in-memory file system. Nothing of it is
/// copied here: the command reads and writes files as it does on a disk, with the options a browser
/// can honour. No tests are run, no feed is asked and there is no git tree.
/// </summary>
internal static class MoverRun
{
    private const string ReportTitle = "# Migration report";
    private static readonly JsonElement s_noFindings = JsonDocument.Parse("[]").RootElement;
    private static int s_runs;

    private static readonly Func<IReadOnlyList<string>, TextWriter, TextWriter, Task<int>> s_command =
        Assembly.Load("Mapsicle.Migrate")
            .GetType("Mapsicle.Migrate.CommandLine", throwOnError: true)!
            .GetMethod("RunAsync")!
            .CreateDelegate<Func<IReadOnlyList<string>, TextWriter, TextWriter, Task<int>>>();

    public static async Task<MigrateResult> RunAsync(string filesJson)
    {
        var folder = $"/move{++s_runs}/project";
        var reportFile = $"/move{s_runs}/report.json";
        try
        {
            var files = JsonSerializer.Deserialize(filesJson, Json.Default.DictionaryStringString)!;
            foreach (var (name, text) in files)
                Write(folder, name, text);

            var (_, preview) = await CommandAsync(folder, "--dry-run");
            var (exitCode, output) = await CommandAsync(folder, "--no-verify", "--report", reportFile);
            if (!File.Exists(reportFile))
                return new MigrateResult(false, exitCode, "", [], "", s_noFindings, "", output.Trim());

            var changed = files.Keys
                .Select(name => (Name: name, Text: File.ReadAllText(Path.Combine(folder, name))))
                .Where(file => file.Text != files[file.Name])
                .ToDictionary(file => file.Name, file => file.Text);
            using var report = JsonDocument.Parse(File.ReadAllText(reportFile));
            return new MigrateResult(
                exitCode == 0,
                exitCode,
                report.RootElement.GetProperty("outcome").GetString()!,
                changed,
                preview[..LineStart(preview, ReportTitle)],
                report.RootElement.GetProperty("findings").Clone(),
                output,
                null);
        }
        catch (Exception error)
        {
            return new MigrateResult(false, null, "", [], "", s_noFindings, "", ErrorText.Of(error));
        }
        finally
        {
            if (Directory.Exists($"/move{s_runs}"))
                Directory.Delete($"/move{s_runs}", recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output)> CommandAsync(string folder, params string[] options)
    {
        var output = new StringWriter();
        var exitCode = await s_command([folder, "--offline", "--allow-dirty", .. options], output, output);
        return (exitCode, output.ToString());
    }

    private static void Write(string folder, string name, string text)
    {
        var path = Path.GetFullPath(Path.Combine(folder, name));
        if (!path.StartsWith(folder + "/", StringComparison.Ordinal))
            throw new ArgumentException($"{name} is not a path inside the project. Use relative paths.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static int LineStart(string text, string line)
        => text.StartsWith(line, StringComparison.Ordinal) ? 0
            : text.IndexOf("\n" + line, StringComparison.Ordinal) is >= 0 and var at ? at + 1
            : text.Length;
}
#endif
