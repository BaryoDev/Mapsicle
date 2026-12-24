using System.ComponentModel;

namespace Mapsicle.Migrate;

internal static class GitTree
{
    /// <summary>The files git has under a folder, relative to it. None when there is no git or no repository.</summary>
    public static async Task<IReadOnlyList<string>> FilesAsync(string folder)
    {
        try
        {
            var result = await ProcessRunner.RunAsync("git", ["ls-files", "-z"], folder);
            return result.ExitCode == 0 ? result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries) : [];
        }
        // A browser cannot start programs at all, and the playground runs the command in one.
        catch (Exception error) when (error is Win32Exception or PlatformNotSupportedException)
        {
            return [];
        }
    }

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
