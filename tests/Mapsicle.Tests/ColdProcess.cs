using System;
using System.Diagnostics;
using System.IO;

namespace Mapsicle.Tests
{
    /// <summary>Maps in a process of its own, where the runtime has optimized nothing yet.</summary>
    internal static class ColdProcess
    {
        internal static string Run(string door)
        {
            var assembly = typeof(ColdProcess).Assembly.Location;
            var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true };
            start.ArgumentList.Add("exec");
            start.ArgumentList.Add("--runtimeconfig");
            start.ArgumentList.Add(Path.ChangeExtension(assembly, ".runtimeconfig.json"));
            start.ArgumentList.Add("--depsfile");
            start.ArgumentList.Add(Path.ChangeExtension(assembly, ".deps.json"));
            start.ArgumentList.Add(assembly);
            start.ArgumentList.Add(door);

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output.Trim();
        }

        private static void Main(string[] args)
        {
            if (args.Length == 1) Console.WriteLine(DeepGraphTests.MapOnASmallStack(args[0]));
        }
    }
}
