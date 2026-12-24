using System.Text;

namespace Mapsicle.Migrate.Tests;

/// <summary>Each way a codebase can name the AutoMapper package, and what is left after the move.</summary>
public sealed class AutoMapperReferenceTests : IDisposable
{
    private const string New = Codebase.New;
    private const string V = Codebase.Version;
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    [Theory]
    // The plain forms.
    [InlineData("<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />", $"<PackageReference Include=\"{New}\" Version=\"{V}\" />")]
    [InlineData("<PackageReference Include=\"automapper\" Version=\"9.0.0\"/>", $"<PackageReference Include=\"{New}\" Version=\"{V}\"/>")]
    [InlineData("<PackageReference Version='10.1.1' Include='AutoMapper'></PackageReference>", $"<PackageReference Version='{V}' Include='{New}'></PackageReference>")]
    [InlineData("<PackageReference Include=\"AutoMapper.Extensions.Microsoft.DependencyInjection\" Version=\"12.0.1\" />", $"<PackageReference Include=\"{New}\" Version=\"{V}\" />")]
    [InlineData("<PackageReference Include=\"AutoMapper\" Version=\"[12.0.1,14)\" />", $"<PackageReference Include=\"{New}\" Version=\"{V}\" />")]
    [InlineData("<PackageReference Include=\"AutoMapper\" Version=\"12.*\" PrivateAssets=\"all\" />", $"<PackageReference Include=\"{New}\" Version=\"{V}\" PrivateAssets=\"all\" />")]
    [InlineData("<PackageReference Include=\"AutoMapper\"><Version>13.0.1</Version></PackageReference>", $"<PackageReference Include=\"{New}\"><Version>{V}</Version></PackageReference>")]
    public async Task OneReference(string before, string after)
    {
        _code.AddProject("App/App.csproj", before);
        var original = _code.Read("App/App.csproj");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Equal(original.Replace(before, after), _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task AReferenceThatTookItsVersionFromAnotherProjectGetsOneOfItsOwn()
    {
        _code.AddProject("Core/Core.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" />");
        _code.AddProject("Web/Web.csproj", "<PackageReference Include=\"AutoMapper\" /><ProjectReference Include=\"../Core/Core.csproj\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{V}\" /><ProjectReference", _code.Read("Web/Web.csproj"));
    }

    [Theory]
    [InlineData("6.4.6", "6.5.0")]
    [InlineData("6.4.0", "6.4.0")]
    [InlineData("6.4.*", "6.4.0")]
    [InlineData("*", "7.0.0")]
    [InlineData("8.0.0", null)]
    [InlineData("", "6.3.0")]
    public void AVersionThatWasNeverPublishedResolvesAsARestoreWould(string asked, string? expected)
        => Assert.Equal(expected, Projects.PackageFeeds.ChooseVersion(["6.3.0", "6.4.0", "6.5.0", "7.0.0"], asked));

    [Fact]
    public async Task BothPackagesBecomeOneReferenceAndTheSpareLineGoes()
    {
        _code.AddProject("App.csproj", """
            <PackageReference Include="AutoMapper" Version="12.0.1" />
                <PackageReference Include="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="12.0.1" />
                <PackageReference Include="Serilog" Version="3.1.1" />
            """);

        await _code.MoveAsync();

        Assert.Equal($"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="{New}" Version="{V}" />
                <PackageReference Include="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>

            """, _code.Read("App.csproj"));
    }

    [Fact]
    public async Task AReferencePerFrameworkKeepsItsConditions()
    {
        _code.Add("App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup Condition="'$(TargetFramework)' == 'net6.0'">
                <PackageReference Include="AutoMapper" Version="12.0.1" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageReference Include="AutoMapper" Version="13.0.1" />
              </ItemGroup>
            </Project>
            """);

        await _code.MoveAsync();

        Assert.Equal($"""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup Condition="'$(TargetFramework)' == 'net6.0'">
                <PackageReference Include="{New}" Version="{V}" />
              </ItemGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net8.0'">
                <PackageReference Include="{New}" Version="{V}" />
              </ItemGroup>
            </Project>
            """, _code.Read("App.csproj"));
    }

    [Fact]
    public async Task AConditionalReferenceGoesWhenAnUnconditionalOneCoversIt()
    {
        _code.Add("App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="12.0.1" Condition="'$(UseDi)' == 'true'" />
                <PackageReference Include="AutoMapper" Version="12.0.1" />
              </ItemGroup>
            </Project>
            """);

        await _code.MoveAsync();

        Assert.Equal($"""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="{New}" Version="{V}" />
              </ItemGroup>
            </Project>
            """, _code.Read("App.csproj"));
    }

    [Fact]
    public async Task CentralVersionsMoveWithTheProjectsThatUseThem()
    {
        _code.Add("Directory.Packages.props", """
            <Project>
              <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="AutoMapper" Version="12.0.1" />
                <PackageVersion Include="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="12.0.1" />
                <PackageVersion Include="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("Core/Core.csproj", "<PackageReference Include=\"AutoMapper\" />");
        _code.AddProject("Web/Web.csproj", "<PackageReference Include=\"AutoMapper.Extensions.Microsoft.DependencyInjection\" VersionOverride=\"11.0.0\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"<PackageReference Include=\"{New}\" />", _code.Read("Core/Core.csproj"));
        Assert.Contains($"<PackageReference Include=\"{New}\" VersionOverride=\"{V}\" />", _code.Read("Web/Web.csproj"));
        Assert.Equal($"""
            <Project>
              <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
              <ItemGroup>
                <PackageVersion Include="{New}" Version="{V}" />
                <PackageVersion Include="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>
            """, _code.Read("Directory.Packages.props"));
    }

    /// <summary>
    /// The SDK that managed versions centrally before NuGet did reads Packages.props, which the files of a
    /// project do not name. The version went into the project instead, and the restore then refused it.
    /// </summary>
    [Theory]
    [InlineData("Directory.Build.targets", "<Project><Sdk Name=\"Microsoft.Build.CentralPackageVersions\" Version=\"2.1.3\" /></Project>", "Packages.props")]
    [InlineData("Directory.Build.targets", "<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.Build.CentralPackageVersions\" /></Project>", "Packages.props")]
    [InlineData("Directory.Build.targets", "<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.Build.CentralPackageVersions/2.1.3\" /></Project>", "Packages.props")]
    [InlineData("Directory.Build.props", "<Project><PropertyGroup><CentralPackagesFile>$(MSBuildThisFileDirectory)eng/Versions.props</CentralPackagesFile></PropertyGroup><Sdk Name=\"Microsoft.Build.CentralPackageVersions\" Version=\"2.1.3\" /></Project>", "eng/Versions.props")]
    public async Task VersionsTheOlderCentralSdkReadsMoveInItsFile(string shared, string content, string versions)
    {
        _code.Add(shared, content);
        _code.Add(versions, """
            <Project>
              <ItemGroup>
                <PackageReference Update="AutoMapper" Version="12.0.1" />
                <PackageReference Update="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("Core/Core.csproj", "<PackageReference Include=\"AutoMapper\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"<PackageReference Include=\"{New}\" />", _code.Read("Core/Core.csproj"));
        Assert.Equal($"""
            <Project>
              <ItemGroup>
                <PackageReference Update="{New}" Version="{V}" />
                <PackageReference Update="Serilog" Version="3.1.1" />
              </ItemGroup>
            </Project>
            """, _code.Read(versions));
    }

    /// <summary>One project that has to stay does not hold back the others, as with the newer central versions.</summary>
    [Fact]
    public async Task TheOlderCentralSdkKeepsTheOldVersionForAProjectThatStays()
    {
        _code.Add("Directory.Build.targets", "<Project><Sdk Name=\"Microsoft.Build.CentralPackageVersions\" Version=\"2.1.3\" /></Project>");
        _code.Add("Packages.props", """
            <Project>
              <ItemGroup>
                <PackageReference Update="AutoMapper" Version="12.0.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("Core/Core.csproj", "<PackageReference Include=\"AutoMapper\" />");
        _code.AddProject("Old/Old.csproj", "<PackageReference Include=\"AutoMapper\" /><Reference Include=\"AutoMapper\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Equal("Old/Old.csproj", Assert.Single(result.Refusals).Where);
        Assert.Contains($"<PackageReference Include=\"{New}\" />", _code.Read("Core/Core.csproj"));
        Assert.Equal($"""
            <Project>
              <ItemGroup>
                <PackageReference Update="AutoMapper" Version="12.0.1" />
                <PackageReference Update="{New}" Version="{V}" />
              </ItemGroup>
            </Project>
            """, _code.Read("Packages.props"));
    }

    /// <summary>Without that SDK nothing reads a file by this name.</summary>
    [Fact]
    public async Task AFileNamedPackagesPropsThatNothingReadsIsLeftAlone()
    {
        const string Unread = "<Project><ItemGroup><PackageReference Update=\"AutoMapper\" Version=\"11.0.0\" /></ItemGroup></Project>";
        _code.Add("Packages.props", Unread);
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");

        await _code.MoveAsync();

        Assert.Equal(Unread, _code.Read("Packages.props"));
        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{V}\" />", _code.Read("App/App.csproj"));
    }

    [Theory]
    [InlineData("Directory.Build.props")]
    [InlineData("Directory.Build.targets")]
    public async Task ASharedReferenceMovesAndTheProjectsOwnDuplicateGoes(string shared)
    {
        _code.Add(shared, """
            <Project>
              <ItemGroup>
                <PackageReference Include="AutoMapper" Version="12.0.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("Web/Web.csproj", "<PackageReference Include=\"AutoMapper.Extensions.Microsoft.DependencyInjection\" Version=\"12.0.1\" />");

        await _code.MoveAsync();

        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{V}\" />", _code.Read(shared));
        Assert.DoesNotContain("PackageReference", _code.Read("Web/Web.csproj"));
    }

    [Fact]
    public async Task AnUpdateItemThatHoldsTheVersionMoves()
    {
        _code.Add("Directory.Build.targets", """
            <Project>
              <ItemGroup>
                <PackageReference Update="AutoMapper" Version="12.0.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"<PackageReference Update=\"{New}\" Version=\"{V}\" />", _code.Read("Directory.Build.targets"));
        Assert.Contains($"<PackageReference Include=\"{New}\" />", _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task AGlobalReferenceMoves()
    {
        _code.Add("Directory.Packages.props", """
            <Project>
              <ItemGroup>
                <GlobalPackageReference Include="AutoMapper" Version="12.0.1" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("App/App.csproj", "");

        await _code.MoveAsync();

        Assert.Contains($"<GlobalPackageReference Include=\"{New}\" Version=\"{V}\" />", _code.Read("Directory.Packages.props"));
    }

    [Fact]
    public async Task AVersionPropertyGoesOnceNothingReadsIt()
    {
        _code.Add("Versions.props", """
            <Project>
              <PropertyGroup>
                <AutoMapperVersion>12.0.1</AutoMapperVersion>
                <SerilogVersion>3.1.1</SerilogVersion>
              </PropertyGroup>
            </Project>
            """);
        _code.Add("Directory.Build.props", "<Project><Import Project=\"$(MSBuildThisFileDirectory)Versions.props\" /></Project>");
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"$(AutoMapperVersion)\" />");

        await _code.MoveAsync();

        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{V}\" />", _code.Read("App/App.csproj"));
        Assert.Equal("""
            <Project>
              <PropertyGroup>
                <SerilogVersion>3.1.1</SerilogVersion>
              </PropertyGroup>
            </Project>
            """, _code.Read("Versions.props"));
    }

    [Fact]
    public async Task AVersionPropertySomethingElseReadsStays()
    {
        _code.AddProject("App/App.csproj", """
            <PackageReference Include="AutoMapper" Version="$(SharedVersion)" />
                <PackageReference Include="Other" Version="$(SharedVersion)" />
            """, "\n    <SharedVersion>12.0.1</SharedVersion>");

        await _code.MoveAsync();

        Assert.Contains("<SharedVersion>12.0.1</SharedVersion>", _code.Read("App/App.csproj"));
        Assert.Contains("<PackageReference Include=\"Other\" Version=\"$(SharedVersion)\" />", _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task ACommentedOutReferenceAndANamespaceImportAreLeftAsTheyAre()
    {
        const string Kept = """
            <Using Include="AutoMapper" />
                <!-- <PackageReference Include="AutoMapper" Version="8.0.0" /> -->
            """;
        _code.AddProject("App.csproj", $"""
            {Kept}
                <PackageReference Include="AutoMapper" Version="12.0.1" />
            """);

        await _code.MoveAsync();

        Assert.Contains(Kept, _code.Read("App.csproj"));
        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{V}\" />", _code.Read("App.csproj"));
    }

    [Fact]
    public async Task ASecondRunChangesNothing()
    {
        _code.Add("Directory.Packages.props", """
            <Project><ItemGroup>
              <PackageVersion Include="AutoMapper" Version="12.0.1" />
            </ItemGroup></Project>
            """);
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" />");
        await _code.MoveAsync();
        var first = _code.Snapshot();

        var second = await _code.MoveAsync();

        Assert.Equal(first, _code.Snapshot());
        Assert.Equal(ExitCodes.Done, second.ExitCode);
        Assert.Contains("Nothing to move.", second.Output);
    }

    [Fact]
    public async Task ADryRunPrintsTheChangeAndWritesNothing()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        var before = _code.Snapshot();

        var result = await _code.MoveAsync("--dry-run");

        Assert.Equal(before, _code.Snapshot());
        Assert.Contains("-    <PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />\n", result.Output);
        Assert.Contains($"+    <PackageReference Include=\"{New}\" Version=\"{V}\" />\n", result.Output);
    }

    public static TheoryData<string> Encodings => new() { "utf-8", "utf-8-bom", "utf-16", "latin1" };

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task ByteOrderMarkEncodingAndLineEndingsSurvive(string name)
    {
        Encoding encoding = name switch
        {
            "utf-8" => new UTF8Encoding(false),
            "utf-8-bom" => new UTF8Encoding(true),
            "utf-16" => new UnicodeEncoding(false, true),
            _ => Encoding.Latin1,
        };
        const string Text = "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\t<!-- caf\u00e9 -->\r\n\t<ItemGroup>\r\n\t\t<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />\r\n\t</ItemGroup>\r\n</Project>";
        _code.Add("App.csproj", Text, encoding);

        await _code.MoveAsync();

        var expected = Text.Replace("Include=\"AutoMapper\" Version=\"12.0.1\"", $"Include=\"{New}\" Version=\"{V}\"");
        Assert.Equal([.. encoding.GetPreamble(), .. encoding.GetBytes(expected)], File.ReadAllBytes(Path.Combine(_code.Root, "App.csproj")));
    }

    [Fact]
    public async Task StringsThatNameTheAssemblyFollowIt()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        _code.Add("Load.cs", """
            var a = Type.GetType("AutoMapper.IMapper, AutoMapper");
            var b = Assembly.Load("AutoMapper");
            var c = "AutoMapper";
            """);

        var result = await _code.MoveAsync();

        Assert.Equal($"""
            var a = Type.GetType("AutoMapper.IMapper, {New}");
            var b = Assembly.Load("{New}");
            var c = "AutoMapper";
            """, _code.Read("Load.cs"));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.Where == "Load.cs:3");
    }

    private const string FileNames = """
        var a = Parser.Open("./AutoMapper.dll");
        var b = Assembly.LoadFrom(@"..\out\AutoMapper.dll");
        var c = Path.Combine(folder, "AutoMapper.dll");
        var d = $"{folder}/AutoMapper.dll";
        var e = "MyAutoMapper.dll";
        var f = "Put AutoMapper.dll next to it, or copy AutoMapper.dll";
        var g = "AutoMapper.dll.config";
        var h = $"{prefix}AutoMapper.dll";
        """;

    /// <summary>Nothing by that name is in the repository, so the code can only mean the file the build puts in the output folder.</summary>
    [Fact]
    public async Task AFileNameInTheBuildOutputFollowsTheAssembly()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        _code.Add("Files.cs", FileNames);
        _code.Add("bin/Debug/AutoMapper.dll", "built");

        var result = await _code.MoveAsync();

        Assert.Equal($$"""
            var a = Parser.Open("./{{New}}.dll");
            var b = Assembly.LoadFrom(@"..\out\{{New}}.dll");
            var c = Path.Combine(folder, "{{New}}.dll");
            var d = $"{folder}/{{New}}.dll";
            var e = "MyAutoMapper.dll";
            var f = "Put AutoMapper.dll next to it, or copy AutoMapper.dll";
            var g = "AutoMapper.dll.config";
            var h = $"{prefix}AutoMapper.dll";
            """, _code.Read("Files.cs"));
        Assert.Equal(["Files.cs:1", "Files.cs:2", "Files.cs:3", "Files.cs:4"], result.Findings.Where(f => f.Kind == "Moved" && f.Where.StartsWith("Files.cs")).Select(f => f.Where));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.Where == "Files.cs:8");
    }

    [Fact]
    public async Task AFileNameThatIsCheckedInIsLeftAlone()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        _code.Add("Files.cs", FileNames);
        _code.Add("samples/AutoMapper.dll", "a library the parser is tested on");

        var result = await _code.MoveAsync();

        Assert.Equal(FileNames, _code.Read("Files.cs"));
        Assert.Contains(New, _code.Read("App.csproj"));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.Where == "Files.cs:1" && f.What.Contains("samples/AutoMapper.dll"));
    }

    /// <summary>A bin folder is build output until git says otherwise.</summary>
    [Fact]
    public async Task AFileCheckedInUnderBinCountsToo()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        _code.Add("Files.cs", FileNames);
        _code.Add("Site/Bin/AutoMapper.dll", "deployed by hand");
        Directory.Delete(Path.Combine(_code.Root, ".git"));
        foreach (var arguments in new[] { new[] { "init", "-q" }, ["add", "-A"] })
            Assert.Equal(0, (await ProcessRunner.RunAsync("git", arguments, _code.Root)).ExitCode);

        var result = await _code.MoveAsync();

        Assert.Equal(FileNames, _code.Read("Files.cs"));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.What.Contains("Site/Bin/AutoMapper.dll"));
    }

    /// <summary>
    /// The add-ons the drop-in contains are no longer in the output folder either. Assembly.Load("AutoMapper.Collection")
    /// was kept without a word, and threw FileNotFoundException when the code ran.
    /// </summary>
    [Fact]
    public async Task StringsThatNameAContainedAddOnFollowIt()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"14.0.0\" /><PackageReference Include=\"AutoMapper.Collection\" Version=\"11.0.0\" />");
        _code.Add("Load.cs", """
            var a = Assembly.Load("AutoMapper.Collection");
            var b = Assembly.Load("AutoMapper.Extensions.ExpressionMapping, Version=8.0.0.0, Culture=neutral, PublicKeyToken=null");
            var c = Type.GetType("AutoMapper.EquivalencyExpression.EquivalentExpressions, AutoMapper.Collection");
            var d = Path.Combine(folder, "AutoMapper.Extensions.EnumMapping.dll");
            var e = Assembly.Load("AutoMapper.Contrib.Autofac.DependencyInjection");
            var f = Type.GetType("AutoMapper.Contrib.Module, AutoMapper.Contrib");
            var g = "AutoMapper.Contrib.dll";
            var h = "AutoMapper.Collection";
            """);
        _code.Add("samples/AutoMapper.dll", "another file");

        var result = await _code.MoveAsync();

        Assert.Equal($"""
            var a = Assembly.Load("{New}");
            var b = Assembly.Load("{New}");
            var c = Type.GetType("AutoMapper.EquivalencyExpression.EquivalentExpressions, {New}");
            var d = Path.Combine(folder, "{New}.dll");
            var e = Assembly.Load("AutoMapper.Contrib.Autofac.DependencyInjection");
            var f = Type.GetType("AutoMapper.Contrib.Module, AutoMapper.Contrib");
            var g = "AutoMapper.Contrib.dll";
            var h = "AutoMapper.Collection";
            """, _code.Read("Load.cs"));
        Assert.Equal(["Load.cs:1", "Load.cs:2", "Load.cs:3", "Load.cs:4"], result.Findings.Where(f => f.Kind == "Moved" && f.Where.StartsWith("Load.cs")).Select(f => f.Where).Order());
        Assert.Equal("Load.cs:8", Assert.Single(result.Findings, f => f.Kind == "Note" && f.Where.StartsWith("Load.cs")).Where);
    }

    [Fact]
    public async Task AnAddOnFileThatIsCheckedInIsLeftAlone()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper.Collection\" Version=\"11.0.0\" />");
        _code.Add("Files.cs", "var a = Parser.Open(\"./AutoMapper.Collection.dll\");");
        _code.Add("samples/AutoMapper.Collection.dll", "a library the parser is tested on");

        var result = await _code.MoveAsync();

        Assert.Equal("var a = Parser.Open(\"./AutoMapper.Collection.dll\");", _code.Read("Files.cs"));
        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.Where == "Files.cs:1" && f.What.Contains("samples/AutoMapper.Collection.dll"));
    }
}
