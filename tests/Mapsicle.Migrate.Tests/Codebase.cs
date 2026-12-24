using System.Text;
using System.Text.Json;

namespace Mapsicle.Migrate.Tests;

/// <summary>A small codebase in a temporary folder, moved by the real command in this process.</summary>
internal sealed class Codebase : IDisposable
{
    public const string New = Destinations.DropInPackage;
    public const string Version = "9.8.7";

    public Codebase()
    {
        Root = Directory.CreateTempSubdirectory("migrate-").FullName;
        Packages = Directory.CreateTempSubdirectory("migrate-packages-").FullName;
        // Stops a file above the temporary folder from counting as part of the codebase.
        Directory.CreateDirectory(Path.Combine(Root, ".git"));
    }

    public string Root { get; }

    /// <summary>Stands in for the local package folder, so no test depends on what this machine has restored.</summary>
    public string Packages { get; }

    public Codebase Add(string path, string text, Encoding? encoding = null)
    {
        var full = Path.Combine(Root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (encoding is null)
            File.WriteAllText(full, text);
        else
            File.WriteAllText(full, text, encoding);
        return this;
    }

    public Codebase AddProject(string path, string items, string properties = "")
        => Add(path, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>{properties}
              </PropertyGroup>
              <ItemGroup>
                {items}
              </ItemGroup>
            </Project>

            """);

    /// <summary>Puts a nuspec in the package folder, as a restore would.</summary>
    public Codebase AddPackage(string id, string version, params string[] dependencies)
        => AddNuspec(id, version, dependencies.Select(d => (d, "1.0.0")));

    /// <summary>A package at 1.0.0 with one dependency on a given version.</summary>
    public Codebase AddRestoredDependency(string id, string dependency, string dependencyVersion)
        => AddNuspec(id, "1.0.0", [(dependency, dependencyVersion)]);

    public Codebase AddVersionedPackage(string id, string version, params (string Id, string Version)[] dependencies) => AddNuspec(id, version, dependencies);

    public Codebase AddVersionedPackage(string id, string version, (string Id, string Version)[] dependencies, string frameworkReference)
        => AddNuspec(id, version, dependencies, $"<frameworkReferences><group targetFramework=\"net8.0\"><frameworkReference name=\"{frameworkReference}\" /></group></frameworkReferences>");

    private Codebase AddNuspec(string id, string version, IEnumerable<(string Id, string Version)> dependencies, string more = "")
    {
        var folder = Path.Combine(Packages, id.ToLowerInvariant(), version);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, id.ToLowerInvariant() + ".nuspec"), $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package><metadata><id>{id}</id><version>{version}</version>
              <dependencies><group targetFramework="net8.0">{string.Concat(dependencies.Select(d => $"<dependency id=\"{d.Id}\" version=\"{d.Version}\" />"))}</group></dependencies>{more}
            </metadata></package>
            """);
        return this;
    }

    public string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    public Dictionary<string, string> Snapshot()
        => Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(Root, f), f => Convert.ToHexString(File.ReadAllBytes(f)));

    public Task<Result> MoveAsync(params string[] extra) => MoveTargetAsync("", extra);

    public Task<Result> MoveTargetAsync(string target, params string[] extra) => RunAsync(target, ["--offline", .. extra]);

    /// <summary>For a test that brings its own feed. Anything that feed lacks would be asked of nuget.org.</summary>
    public Task<Result> MoveOnlineAsync(params string[] extra) => RunAsync("", extra);

    private async Task<Result> RunAsync(string target, string[] extra)
    {
        var reportPath = Path.Combine(Packages, "report.json");
        string[] args = [Path.Combine(Root, target), "--no-verify", "--allow-dirty", "--package-version", Version, "--report", reportPath, .. extra];
        var output = new StringWriter();
        var exitCode = await new Migration(Options.Parse(args), output, Packages).RunAsync();
        using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
        var findings = document.RootElement.GetProperty("findings").EnumerateArray()
            .Select(f => new Found(f.GetProperty("kind").GetString()!, f.GetProperty("where").GetString()!, f.GetProperty("what").GetString()!))
            .ToList();
        return new Result(exitCode, output.ToString(), findings);
    }

    public void Dispose()
    {
        Directory.Delete(Root, recursive: true);
        Directory.Delete(Packages, recursive: true);
    }
}

internal sealed record Found(string Kind, string Where, string What);

internal sealed record Result(int ExitCode, string Output, IReadOnlyList<Found> Findings)
{
    public IEnumerable<Found> Refusals => Findings.Where(f => f.Kind == "Refused");
}
