using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Mapsicle.Compat.Advisories.Tests;

/// <summary>
/// The three AutoMapper advisories and the same recursion on other paths, against the drop-in. A stack
/// overflow ends the process and cannot be caught, so every case runs in a process of its own.
/// </summary>
public class DeepGraphTests
{
    private const int SmallThreadKB = 256;
    private const int WindowsDefaultKB = 1024;

    public static TheoryData<string> CasesThatGetDeeper { get; } = new(ListCases().Except(["cycle", "project-to"]));

    [Fact]
    public void EveryCaseTheProgramKnowsIsRunHere()
    {
        Assert.Equal(19, ListCases().Length);
    }

    [Fact]
    public void AStackOverflowInTheProgramIsSeen()
    {
        var (exitCode, _) = Run("overflow");

        Assert.NotEqual(0, exitCode);
    }

    [Theory]
    [MemberData(nameof(CasesThatGetDeeper))]
    public void AShallowGraphKeepsEveryLevel(string name)
    {
        var result = Result(name, levels: 5, stackKB: SmallThreadKB);

        Assert.Equal("all-data", result.GetProperty("outcome").GetString());
        Assert.Equal(5, result.GetProperty("found").GetInt32());
    }

    [Theory]
    [MemberData(nameof(CasesThatGetDeeper))]
    public void AVeryDeepGraphThrowsAndLosesNothingSilently(string name)
    {
        foreach (var levels in (int[])[30_000, 1_000_000])
        {
            var result = Result(name, levels, SmallThreadKB);

            Assert.Equal("threw", result.GetProperty("outcome").GetString());
            Assert.Equal("map", result.GetProperty("during").GetString());
            Assert.Equal("AutoMapper.MappingTooDeepException", result.GetProperty("exception")[0].GetString());
        }
    }

    [Theory]
    [InlineData("CVE-2026-32933")]
    [InlineData("CVE-2026-128082")]
    public void ThePrintedProofsOfConceptThrowOnAWindowsSizedStack(string name)
    {
        var result = Result(name, levels: 30_000, WindowsDefaultKB);

        Assert.Equal("threw", result.GetProperty("outcome").GetString());
        Assert.Equal("AutoMapper.MappingTooDeepException", result.GetProperty("exception")[0].GetString());
    }

    [Fact]
    public void ASelfReferenceIsKept()
    {
        Assert.Equal("all-data", Result("cycle", levels: 1, SmallThreadKB).GetProperty("outcome").GetString());
    }

    [Fact]
    public void AProjectionStopsAtTheLevelTheConfigurationAllowsHoweverDeepTheData()
    {
        Assert.Equal(1, Result("project-to", levels: 1_000_000, SmallThreadKB).GetProperty("found").GetInt32());
    }

    private static string[] ListCases() => Run("list").Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static JsonElement Result(string name, int levels, int stackKB)
    {
        var (exitCode, output) = Run(name, levels.ToString(), stackKB.ToString());

        Assert.True(exitCode == 0, $"{name} at {levels} levels ended the process with exit code {exitCode}.\n{output}");
        return JsonDocument.Parse(output.TrimEnd().Split('\n')[^1]).RootElement;
    }

    private static (int ExitCode, string Output) Run(params string[] arguments)
    {
        var program = typeof(DeepGraphTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "Program").Value!;
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.Environment["DOTNET_DbgEnableMiniDump"] = "0";
        start.ArgumentList.Add(Path.GetFullPath(program));
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }
}
