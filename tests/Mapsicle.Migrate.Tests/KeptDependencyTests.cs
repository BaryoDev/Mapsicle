using System.Text.RegularExpressions;
using Mapsicle.Migrate.Projects;

namespace Mapsicle.Migrate.Tests;

/// <summary>A package the code used without naming it, because the replaced package brought it.</summary>
public sealed class KeptDependencyTests : IDisposable
{
    private const string Logging = "Microsoft.Extensions.Logging";
    private const string LogsAMessage = "using Microsoft.Extensions.Logging; class A { ILogger<A> _log; }";
    private readonly Codebase _code = new();

    public KeptDependencyTests()
    {
        _code.AddVersionedPackage("AutoMapper", "15.0.1", (Logging, "8.0.0"), ("Microsoft.Extensions.Options", "8.0.0"), ("Unused.Thing", "3.0.0"));
        _code.AddVersionedPackage("AutoMapper", "14.0.0", ("Microsoft.Extensions.Options", "8.0.0"));
        _code.AddVersionedPackage("MediatR", "13.0.0", (Logging, "8.0.1"));
        _code.AddVersionedPackage("MediatR", "12.5.0", ("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0"));
        _code.AddVersionedPackage(Logging, "8.0.0", (Logging + ".Abstractions", "8.0.0"), ("Microsoft.Extensions.DependencyInjection", "8.0.0"));
        _code.AddVersionedPackage(Logging, "8.0.1", (Logging + ".Abstractions", "8.0.0"), ("Microsoft.Extensions.DependencyInjection", "8.0.0"));
        _code.AddVersionedPackage(Logging + ".Abstractions", "8.0.0", ("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0"));
        _code.AddVersionedPackage("Microsoft.Extensions.DependencyInjection", "8.0.0", ("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0"));
        _code.AddVersionedPackage("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0");
        _code.AddVersionedPackage("Microsoft.Extensions.Options", "8.0.0", ("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0"));
        _code.AddVersionedPackage("Unused.Thing", "3.0.0");
        _code.AddVersionedPackage("Brings.Logging", "1.0.0", (Logging, "8.0.0"));
        _code.AddVersionedPackage("Brings.AspNetCore", "1.0.0", [], frameworkReference: "Microsoft.AspNetCore.App");
        _code.AddVersionedPackage("Brings.Nothing", "1.0.0");
        foreach (var version in new[] { "8.0.0", "8.0.1" })
            _code.AddAssembly(Logging, version, "net8.0", "namespace Microsoft.Extensions.Logging { public class LoggerFactory { } }");
        _code.AddAssembly(Logging + ".Abstractions", "8.0.0", "net8.0", "namespace Microsoft.Extensions.Logging { public interface ILogger<T> { } }");
        _code.AddAssembly("Microsoft.Extensions.DependencyInjection.Abstractions", "8.0.0", "net8.0",
            "namespace Microsoft.Extensions.DependencyInjection { public interface IServiceCollection { } public static class Extensions { public static void AddKeyedSingleton<T>(this IServiceCollection services, object key) { } } }");
        _code.AddAssembly("Unused.Thing", "3.0.0", "net8.0", "namespace Unused.Things { public class Widget { } }");
    }

    public void Dispose() => _code.Dispose();

    private static string Reference(string id, string version) => $"<PackageReference Include=\"{id}\" Version=\"{version}\" />";

    private int Count(string id, string path = "App.csproj") => Regex.Matches(_code.Read(path), $"Include=\"{Regex.Escape(id)}\"").Count;

    [Theory]
    [InlineData("AutoMapper", "15.0.1", "8.0.0")]
    [InlineData("MediatR", "13.0.0", "8.0.1")]
    public async Task APackageOnlyTheOldOneBroughtGetsAReferenceWhereItIsUsed(string old, string version, string expected)
    {
        _code.AddProject("App.csproj", Reference(old, version) + "\n    " + Reference("Brings.Nothing", "1.0.0"));
        _code.Add("A.cs", LogsAMessage);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"\n    {Reference(Logging, expected)}\n  </ItemGroup>", _code.Read("App.csproj"));
        Assert.DoesNotContain("Unused.Thing", _code.Read("App.csproj"));
        Assert.Contains(result.Findings, f => f.Kind == "Moved" && f.What.StartsWith($"{Logging} {expected} is added"));
        var once = _code.Snapshot();
        await _code.MoveAsync();
        Assert.Equal(once, _code.Snapshot());
    }

    /// <summary>
    /// The replaced library itself is not a lost package. It was added back next to its replacement,
    /// and every type then existed twice.
    /// </summary>
    [Theory]
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", "12.0.0", "AutoMapper", "12.0.0")]
    [InlineData("FluentAssertions.Json", "8.0.0", "FluentAssertions", "8.0.0")]
    public async Task TheReplacedLibraryIsNotAddedBackWhenACompanionPackageBroughtIt(string companion, string version, string library, string itsVersion)
    {
        _code.AddVersionedPackage(library, itsVersion);
        _code.AddVersionedPackage(companion, version, (library, itsVersion), (Logging, "8.0.0"));
        _code.AddProject("App.csproj", Reference(companion, version));
        _code.Add("A.cs", $"using {library}; using Microsoft.Extensions.Logging; class A {{ ILogger<A> _log; }}");

        await _code.MoveAsync();

        Assert.Equal(0, Count(library));
        Assert.Equal(1, Count(Logging));
    }

    [Fact]
    public async Task TwoLibrariesThatBothBroughtItAreBothCountedAsGone()
    {
        _code.AddProject("App.csproj", Reference("AutoMapper", "15.0.1") + Reference("MediatR", "13.0.0"));
        _code.Add("A.cs", LogsAMessage);

        await _code.MoveAsync();

        Assert.Contains(Reference(Logging, "8.0.1"), _code.Read("App.csproj"));
        Assert.Equal(1, Count(Logging));
    }

    [Theory]
    [InlineData("class A { }", "")]
    [InlineData(LogsAMessage, "<PackageReference Include=\"Brings.Logging\" Version=\"1.0.0\" />")]
    [InlineData(LogsAMessage, "<PackageReference Include=\"Brings.AspNetCore\" Version=\"1.0.0\" />")]
    [InlineData(LogsAMessage, "<FrameworkReference Include=\"Microsoft.AspNetCore.App\" />")]
    public async Task NothingIsAddedWhenItIsNotUsedOrStillComesFromElsewhere(string code, string other)
    {
        _code.AddProject("App.csproj", Reference("AutoMapper", "15.0.1") + other);
        _code.Add("A.cs", code);

        var result = await _code.MoveAsync();

        Assert.Equal(0, Count(Logging));
        Assert.DoesNotContain(result.Findings, f => f.What.Contains(Logging));
    }

    [Fact]
    public async Task WhatWasAddedToAReferencedProjectReachesTheProjectsAboveIt()
    {
        _code.AddProject("Core/Core.csproj", Reference("AutoMapper", "15.0.1"));
        _code.Add("Core/A.cs", LogsAMessage);
        _code.AddProject("Web/Web.csproj", "<ProjectReference Include=\"../Core/Core.csproj\" />");
        _code.Add("Web/B.cs", LogsAMessage);

        await _code.MoveAsync();

        Assert.Equal(1, Count(Logging, "Core/Core.csproj"));
        Assert.Equal(0, Count(Logging, "Web/Web.csproj"));
    }

    [Fact]
    public async Task AProjectThatOnlyGotItThroughAnotherOneGetsItsOwnReference()
    {
        _code.AddProject("Core/Core.csproj", Reference("AutoMapper", "15.0.1"));
        _code.AddProject("Web/Web.csproj", "<ProjectReference Include=\"../Core/Core.csproj\" />");
        _code.Add("Web/B.cs", LogsAMessage);

        await _code.MoveAsync();

        Assert.Equal(0, Count(Logging, "Core/Core.csproj"));
        Assert.Contains($"  <ItemGroup>\n    {Reference(Logging, "8.0.0")}\n  </ItemGroup>\n</Project>", _code.Read("Web/Web.csproj"));
    }

    [Fact]
    public async Task CentralVersionsGetTheVersionAndTheProjectTheReference()
    {
        _code.Add("Directory.Packages.props", """
            <Project>
              <ItemGroup>
                <PackageVersion Include="AutoMapper" Version="15.0.1" />
                <PackageVersion Include="MediatR" Version="13.0.0" />
              </ItemGroup>
            </Project>
            """);
        foreach (var (name, package) in new[] { ("A", "AutoMapper"), ("B", "MediatR"), ("C", "AutoMapper") })
        {
            _code.AddProject($"{name}/{name}.csproj", $"<PackageReference Include=\"{package}\" />");
            _code.Add($"{name}/A.cs", LogsAMessage);
        }

        await _code.MoveAsync();

        Assert.Equal(1, Count(Logging, "Directory.Packages.props"));
        Assert.Contains($"\n    <PackageVersion Include=\"{Logging}\" Version=\"8.0.1\" />\n  </ItemGroup>", _code.Read("Directory.Packages.props"));
        Assert.Contains($"<PackageReference Include=\"{Logging}\" />", _code.Read("A/A.csproj"));
        Assert.Contains($"<PackageReference Include=\"{Logging}\" />", _code.Read("B/B.csproj"));
    }

    [Fact]
    public async Task TheOlderCentralSdkGetsTheVersionInItsOwnForm()
    {
        _code.Add("Directory.Build.targets", "<Project><Sdk Name=\"Microsoft.Build.CentralPackageVersions\" Version=\"2.1.3\" /></Project>");
        _code.Add("Packages.props", """
            <Project>
              <ItemGroup>
                <PackageReference Update="AutoMapper" Version="15.0.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("A/A.csproj", "<PackageReference Include=\"AutoMapper\" />");
        _code.Add("A/A.cs", LogsAMessage);

        await _code.MoveAsync();

        Assert.Contains($"\n    <PackageReference Update=\"{Logging}\" Version=\"8.0.0\" />\n  </ItemGroup>", _code.Read("Packages.props"));
        Assert.Contains($"<PackageReference Include=\"{Logging}\" />", _code.Read("A/A.csproj"));
    }

    [Theory]
    [InlineData("services.AddKeyedSingleton<A>(1);", 1)]
    [InlineData("services.AddSingleton<A>();", 0)]
    public async Task KeyedServicesKeepTheVersionThatHasThem(string call, int expected)
    {
        _code.AddProject("App.csproj", Reference("AutoMapper", "14.0.0"));
        _code.Add("A.cs", "using Microsoft.Extensions.DependencyInjection;\n" + call);

        await _code.MoveAsync();

        Assert.Equal(expected, Count("Microsoft.Extensions.DependencyInjection.Abstractions"));
    }

    [Fact]
    public async Task WhenAPackageCannotBeReadTheReportSaysWhatMayBeMissing()
    {
        _code.AddProject("App.csproj", Reference("AutoMapper", "15.0.1") + Reference("Not.Readable", "1.0.0"));
        _code.Add("A.cs", LogsAMessage);

        var result = await _code.MoveAsync();

        Assert.Equal(1, Count(Logging));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.What.Contains($"{Logging} 8.0.0 is added") && f.What.Contains("not all of them could be read"));
    }

    [Theory]
    [InlineData("net8.0", "Net")]
    [InlineData("net9.0-windows", "Net")]
    [InlineData("net6.0", "Standard21")]
    [InlineData("netcoreapp2.1", "Standard20")]
    [InlineData("net48", "Framework")]
    [InlineData("net472", "Framework")]
    [InlineData("net45", "")]
    public void AProjectGetsTheDependenciesOfTheClosestFrameworkOnly(string framework, string expected)
    {
        PackageDependency[] all =
        [
            new("Net", "1.0.0", "net8.0"), new("Standard20", "1.0.0", ".NETStandard2.0"),
            new("Standard21", "1.0.0", ".NETStandard2.1"), new("Framework", "1.0.0", ".NETFramework4.6.2"),
        ];

        Assert.Equal(expected, string.Join(" ", TargetFrameworks.Nearest(framework, all).Select(d => d.Id)));
    }

    [Fact]
    public async Task WhenTheReplacedPackageItselfCannotBeReadTheReportSaysSoOnce()
    {
        _code.AddProject("A/A.csproj", Reference("AutoMapper", "13.0.1"));
        _code.AddProject("B/B.csproj", Reference("AutoMapper", "13.0.1"));
        _code.AddProject("C/C.csproj", Reference("AutoMapper", "15.0.1"));

        var result = await _code.MoveAsync();

        var note = Assert.Single(result.Findings, f => f.Kind == "Note" && f.What.Contains("could not be read in full"));
        Assert.StartsWith("what AutoMapper 13.0.1 brings", note.What);
    }

    /// <summary>
    /// System.ComponentModel.Annotations holds System.ComponentModel.DataAnnotations. The tool looked
    /// for the package's name in the code, so the [Required] of a .NET Standard project stopped compiling.
    /// </summary>
    [Theory]
    [InlineData("netstandard2.1", 1)]
    [InlineData("net8.0", 0)]
    public async Task APackageIsKeptForTheTypesInItWhateverItsNameIs(string framework, int expected)
    {
        const string annotations = "System.ComponentModel.Annotations";
        _code.AddVersionedPackage("AutoMapper", "10.1.1", (annotations, "4.7.0"));
        _code.AddVersionedPackage(annotations, "4.7.0");
        _code.AddAssembly(annotations, "4.7.0", "netstandard2.1", "namespace System.ComponentModel.DataAnnotations { public class RequiredAttribute : System.Attribute { } }");
        _code.Add("App.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup>{Reference("AutoMapper", "10.1.1")}</ItemGroup></Project>");
        _code.Add("A.cs", "using System.ComponentModel.DataAnnotations; class A { [Required] public string B { get; set; } }");

        await _code.MoveAsync();

        Assert.Equal(expected, Count(annotations));
    }

    /// <summary>Odd.Package puts its types in Other.Names, and an extension method in a namespace others share.</summary>
    [Theory]
    [InlineData("using Other.Names; class A { Gadget _g; }", 1)]
    [InlineData("class A { Other.Names.Gadget _g; }", 1)]
    [InlineData("namespace Other.Names.Mine { class A { Gadget _g; } }", 1)]
    [InlineData("using Other.Names; class A { }", 1)]
    [InlineData("using Shared.Names; class A { void B(string text) => text.Polish(); }", 1)]
    [InlineData("using Shared.Names; class A { void B(string text) => text.Trim(); }", 0)]
    [InlineData("class A { void B(string text) => text.Polish(); }", 0)]
    [InlineData("class Gadget { } class A { Gadget _g; }", 0)]
    [InlineData("class A { /* Other.Names.Gadget */ string _s = \"using Other.Names; Gadget\"; }", 0)]
    public async Task APackageIsKeptOnlyWhenTheCodeUsesSomethingInIt(string code, int expected)
    {
        AddOddPackage();
        _code.AddAssembly("Brings.Nothing", "1.0.0", "net8.0", "namespace Shared.Names { public class Other { } }");
        _code.AddProject("App.csproj", Reference("AutoMapper", "13.0.0") + Reference("Brings.Nothing", "1.0.0"));
        _code.Add("A.cs", code);

        var result = await _code.MoveAsync();

        Assert.Equal(expected, Count("Odd.Package"));
        Assert.Equal(expected, result.Findings.Count(f => f.Kind == "Moved" && f.What.StartsWith("Odd.Package 2.0.0 is added")));
    }

    [Fact]
    public async Task ARazorFileCountsAsCode()
    {
        AddOddPackage();
        _code.AddProject("App.csproj", Reference("AutoMapper", "13.0.0"));
        _code.Add("Page.razor", "@using Other.Names\n<p>@(new Gadget())</p>");

        await _code.MoveAsync();

        Assert.Equal(1, Count("Odd.Package"));
    }

    /// <summary>A reference too many does no harm. One too few breaks the build.</summary>
    [Theory]
    [InlineData("net8.0", "not an assembly")]
    [InlineData("net45", null)]
    public async Task APackageWhoseTypesCannotBeReadIsKeptAndTheReportSaysSo(string folder, string? content)
    {
        AddOddPackage(folder);
        if (content is not null)
            File.WriteAllText(Path.Combine(_code.Packages, "odd.package", "2.0.0", "lib", folder, "Odd.Package.dll"), content);
        _code.AddProject("App.csproj", Reference("AutoMapper", "13.0.0"));
        _code.Add("A.cs", "class A { }");

        var result = await _code.MoveAsync();

        Assert.Equal(1, Count("Odd.Package"));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.What.StartsWith("Odd.Package 2.0.0 is added") && f.What.Contains("could not be read"));
    }

    private void AddOddPackage(string folder = "net8.0")
    {
        _code.AddVersionedPackage("AutoMapper", "13.0.0", ("Odd.Package", "2.0.0"));
        _code.AddVersionedPackage("Odd.Package", "2.0.0");
        _code.AddAssembly("Odd.Package", "2.0.0", folder, """
            namespace Other.Names { public class Gadget { } }
            namespace Shared.Names { public static class Texts { public static string Polish(this string text) => text; } }
            """);
    }

    /// <summary>The list in the tool is written by hand, so it is held against the project it describes.</summary>
    [Fact]
    public void TheDropInsOwnDependenciesAreTheOnesItsProjectNames()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Mapsicle.sln")))
            folder = folder.Parent!;
        var project = File.ReadAllText(Path.Combine(folder.FullName, "src", Destinations.DropInPackage, Destinations.DropInPackage + ".csproj"));
        var group = Regex.Match(project, @"<ItemGroup Condition=""'\$\(TargetFramework\)' != 'netstandard2.0'"">(.*?)</ItemGroup>", RegexOptions.Singleline).Groups[1].Value;
        var named = Regex.Matches(group, @"Include=""([^""]+)"" VersionOverride=""([^""]+)""").Select(m => (m.Groups[1].Value, m.Groups[2].Value)).ToList();

        Assert.Equal(2, named.Count);
        Assert.All(named, n => Assert.Equal(n.Item2, Destinations.DropInDependencies[n.Item1]));
    }
}
