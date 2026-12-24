using System.Diagnostics;
using System.Text;

namespace Mapsicle.Migrate;

internal sealed record ProcessResult(int ExitCode, string Output);

internal static class ProcessRunner
{
    private static readonly TimeSpan LastOutput = TimeSpan.FromSeconds(5);

    public static async Task<ProcessResult> RunAsync(string file, IEnumerable<string> arguments, string folder, TimeSpan? timeout = null)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        // dotnet tells its children which SDK started them. Passed on, that would override the
        // global.json of the code being moved.
        foreach (var name in new[] { "MSBUILD_EXE_PATH", "MSBuildSDKsPath", "MSBuildExtensionsPath", "DOTNET_HOST_PATH" })
            start.Environment.Remove(name);
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
        // Build workers would otherwise stay on the machine after the command has finished.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Exited += (_, _) => exited.TrySetResult();
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var cancel = new CancellationTokenSource(timeout ?? TimeSpan.FromHours(2));
        try
        {
            await exited.Task.WaitAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            return new ProcessResult(-1, $"{output}\nStopped after {timeout}.");
        }
        // WaitForExitAsync also waits for the output to close, and a worker the command left running
        // keeps it open for as long as it lives.
        await Task.WhenAny(process.WaitForExitAsync(CancellationToken.None), Task.Delay(LastOutput, CancellationToken.None));
        lock (output)
            return new ProcessResult(process.ExitCode, output.ToString());

        void Append(string? line)
        {
            if (line is null)
                return;
            lock (output)
                output.AppendLine(line);
        }
    }
}
