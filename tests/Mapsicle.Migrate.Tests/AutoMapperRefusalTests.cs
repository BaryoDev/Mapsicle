namespace Mapsicle.Migrate.Tests;

/// <summary>
/// What the move will not do, each beside a project in the same codebase that does move, since a
/// tool that refused everything would pass the first half of every test here.
/// </summary>
public sealed class AutoMapperRefusalTests : IDisposable
{
    private const string New = Codebase.New;
    private const string Plain = "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />";
    private readonly Codebase _code = new();

    public AutoMapperRefusalTests() => _code.AddProject("Control/Control.csproj", Plain);

    public void Dispose() => _code.Dispose();

    private async Task<Found> MoveAndExpectOneRefusal(string project)
    {
        var before = _code.Read(project);
        var result = await _code.MoveAsync();
        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Equal(before, _code.Read(project));
        Assert.Contains(New, _code.Read("Control/Control.csproj"));
        return Assert.Single(result.Refusals);
    }

    [Fact]
    public async Task PackagesConfig()
    {
        _code.Add("Old/Old.csproj", "<Project ToolsVersion=\"15.0\"><ItemGroup /></Project>");
        _code.Add("Old/packages.config", "<packages><package id=\"AutoMapper\" version=\"9.0.0\" /></packages>");

        var refusal = await MoveAndExpectOneRefusal("Old/Old.csproj");

        Assert.Equal("Old/Old.csproj", refusal.Where);
        Assert.Contains("packages.config", refusal.What);
    }

    [Fact]
    public async Task AnAssemblyReference()
    {
        _code.AddProject("Old/Old.csproj", "<Reference Include=\"AutoMapper, Version=9.0.0.0\"><HintPath>..\\lib\\AutoMapper.dll</HintPath></Reference>");

        Assert.Contains("assembly file", (await MoveAndExpectOneRefusal("Old/Old.csproj")).What);
    }

    [Fact]
    public async Task ACentralVersionThatIsNowhere()
    {
        _code.Add("Lost/Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup></Project>");
        _code.AddProject("Lost/Lost.csproj", "<PackageReference Include=\"AutoMapper\" />");

        Assert.Contains("version of AutoMapper was not found", (await MoveAndExpectOneRefusal("Lost/Lost.csproj")).What);
    }

    [Fact]
    public async Task AnExtensionThatBringsAutoMapperBack()
    {
        _code.AddPackage("AutoMapper.Collection.EntityFrameworkCore", "9.0.0", "AutoMapper");
        _code.AddProject("Ext/Ext.csproj", $"""
            {Plain}
                <PackageReference Include="AutoMapper.Collection.EntityFrameworkCore" Version="9.0.0" />
            """);

        var refusal = await MoveAndExpectOneRefusal("Ext/Ext.csproj");

        Assert.Contains("AutoMapper.Collection.EntityFrameworkCore -> AutoMapper", refusal.What);
    }

    [Theory]
    [InlineData("AutoMapper.Contrib.Autofac.DependencyInjection", "7.2.0", "RegisterAutoMapper")]
    [InlineData("AutoMapper.Collection.EntityFrameworkCore", "9.0.0", "UseEntityFrameworkCoreModel")]
    public async Task ACompanionTheDropInDoesNotContainSaysWhatToWriteInstead(string id, string version, string replaced)
    {
        _code.AddPackage(id, version, "AutoMapper").AddPackage("Other.Extension", "1.0.0", "AutoMapper");
        _code.AddProject("Ext/Ext.csproj", $"{Plain}<PackageReference Include=\"{id}\" Version=\"{version}\" />");
        _code.AddProject("Other/Other.csproj", $"{Plain}<PackageReference Include=\"Other.Extension\" Version=\"1.0.0\" />");

        var refusals = (await _code.MoveAsync()).Refusals.ToDictionary(r => r.Where, r => r.What);

        Assert.Contains($"replaces {replaced}", refusals["Ext/Ext.csproj"]);
        Assert.Contains("migrating-from-automapper.md#two-packages-to-replace-by-hand", refusals["Ext/Ext.csproj"]);
        Assert.DoesNotContain("migrating-from-automapper.md", refusals["Other/Other.csproj"]);
    }

    [Fact]
    public async Task APackageThatBringsAutoMapperBackThroughAnother()
    {
        _code.AddPackage("Framework.Web", "1.0.0", "Framework.Mapping");
        _code.AddPackage("Framework.Mapping", "1.0.0", "AutoMapper");
        _code.AddProject("Ext/Ext.csproj", $"""
            {Plain}
                <PackageReference Include="Framework.Web" Version="1.0.0" />
            """);

        Assert.Contains("Framework.Web -> Framework.Mapping -> AutoMapper", (await MoveAndExpectOneRefusal("Ext/Ext.csproj")).What);
    }

    [Fact]
    public async Task APackageWithoutThatDependencyIsNoObstacle()
    {
        _code.AddPackage("AutoMapper.Lookalike", "1.0.0", "Something.Else").AddPackage("Something.Else", "1.0.0");
        _code.AddProject("Ext/Ext.csproj", $"""
            {Plain}
                <PackageReference Include="AutoMapper.Lookalike" Version="1.0.0" />
            """);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains(New, _code.Read("Ext/Ext.csproj"));
    }

    [Fact]
    public async Task AnExtensionWhoseDependenciesCannotBeRead()
    {
        _code.AddProject("Ext/Ext.csproj", $"""
            {Plain}
                <PackageReference Include="AutoMapper.Unreadable" Version="1.0.0" />
            """);

        Assert.Contains("could not be read", (await MoveAndExpectOneRefusal("Ext/Ext.csproj")).What);
    }

    [Fact]
    public async Task EveryProjectThatSharesTypesWithARefusedOneStaysAndTheCentralFileServesBoth()
    {
        _code.Add("Directory.Packages.props", """
            <Project>
              <ItemGroup>
                <PackageVersion Include="AutoMapper" Version="12.0.1" />
                <PackageVersion Include="AutoMapper.Collection.EntityFrameworkCore" Version="9.0.0" />
              </ItemGroup>
            </Project>
            """);
        _code.AddPackage("AutoMapper.Collection.EntityFrameworkCore", "9.0.0", "AutoMapper");
        const string Central = "<PackageReference Include=\"AutoMapper\" />";
        _code.AddProject("Data/Data.csproj", $"{Central}<PackageReference Include=\"AutoMapper.Collection.EntityFrameworkCore\" />");
        _code.AddProject("Core/Core.csproj", Central);
        _code.AddProject("Tests/Tests.csproj", "<ProjectReference Include=\"..\\Data\\Data.csproj\" /><ProjectReference Include=\"../Core/Core.csproj\" />");
        _code.AddProject("Alone/Alone.csproj", Central);
        var core = _code.Read("Core/Core.csproj");

        var result = await _code.MoveAsync();

        Assert.Equal(["Core/Core.csproj", "Data/Data.csproj"], result.Refusals.Select(r => r.Where).Order());
        Assert.Equal(core, _code.Read("Core/Core.csproj"));
        Assert.Contains($"<PackageReference Include=\"{New}\" />", _code.Read("Alone/Alone.csproj"));
        Assert.Equal($"""
            <Project>
              <ItemGroup>
                <PackageVersion Include="AutoMapper" Version="12.0.1" />
                <PackageVersion Include="{New}" Version="{Codebase.Version}" />
                <PackageVersion Include="AutoMapper.Collection.EntityFrameworkCore" Version="9.0.0" />
              </ItemGroup>
            </Project>
            """, _code.Read("Directory.Packages.props"));
    }

    [Fact]
    public async Task StaticCallsFromBeforeVersion9AreListed()
    {
        _code.AddProject("Old/Old.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"8.1.1\" />");
        _code.Add("Old/Startup.cs", """
            using AutoMapper;
            class Startup
            {
                void Go()
                {
                    Mapper.Initialize(c => c.CreateMap<A, B>());
                    var b = Mapper.Map<B>(new A());
                }
            }
            """);

        var refusal = await MoveAndExpectOneRefusal("Old/Old.csproj");

        Assert.Contains("Mapper.Initialize at Old/Startup.cs:6", refusal.What);
        Assert.Contains("Mapper.Map at Old/Startup.cs:7", refusal.What);
    }

    [Fact]
    public async Task Version8ThatOnlyUsesAnInstanceMoves()
    {
        _code.AddProject("Old/Old.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"8.1.1\" />");
        _code.Add("Old/Service.cs", "class Service { IMapper Mapper { get; } B Go(A a) => Mapper.Map<B>(a); }");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains(New, _code.Read("Old/Old.csproj"));
    }

    [Fact]
    public async Task AFileThatIsNotReadableAsXml()
    {
        _code.Add("Broken/Broken.csproj", "<Project><ItemGroup><PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" /></Project>");

        Assert.Contains("not readable as XML", (await MoveAndExpectOneRefusal("Broken/Broken.csproj")).What);
    }

    [Fact]
    public async Task OneItemThatSharesItsVersionWithAnotherPackage()
    {
        _code.AddProject("List/List.csproj", "<PackageReference Include=\"AutoMapper;Other\" Version=\"12.0.1\" />");

        Assert.Contains("share one version", (await MoveAndExpectOneRefusal("List/List.csproj")).What);
    }
}
