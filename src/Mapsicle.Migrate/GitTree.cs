using System.ComponentModel;

namespace Mapsicle.Migrate;

internal static class GitTree
{
    /// <summary>Why it is not safe to edit here, or null when every change can be seen and undone with git.</summary>
    public static async Task<string?> ProblemAsync(string folder)
    {
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync("git", ["status", "--porcelain"], folder);
        }
        catch (Win32Exception)
        {
            return "git was not found, so there would be no way to see or undo the changes.";
        }
        if (result.ExitCode != 0)
            return $"{folder} is not in a git repository, so there would be no way to see or undo the changes.";
        var changes = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return changes.Length == 0
            ? null
            : $"the git tree has {changes.Length} uncommitted change{(changes.Length == 1 ? "" : "s")}, starting with {changes[0].Trim()}.";
    }
}
