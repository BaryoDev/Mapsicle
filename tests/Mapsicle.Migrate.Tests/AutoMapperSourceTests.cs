namespace Mapsicle.Migrate.Tests;

/// <summary>Source written for AutoMapper before 11, where the drop-in follows version 14.</summary>
public sealed class AutoMapperSourceTests : IDisposable
{
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    private static string Reference(string version, string id = "AutoMapper") => $"<PackageReference Include=\"{id}\" Version=\"{version}\" />";

    [Fact]
    public async Task ATypeThatChangedNamespaceGetsItsUsingAndNothingElseChanges()
    {
        _code.AddProject("App.csproj", Reference("10.1.1"));
        const string source = "using System;\r\nusing AutoMapper;\r\n\r\nclass A { TypePair Pair; ObjectMapper<A, A> Mapper; }\r\n";
        _code.Add("A.cs", source);
        _code.Add("B.cs", "using AutoMapper;\nclass B { AutoMapper.TypePair Pair; object ObjectMapper; object C() => ObjectMapper; }\n");

        await _code.MoveAsync();

        Assert.Equal(source.Replace("using AutoMapper;", "using AutoMapper;\r\nusing AutoMapper.Internal;\r\nusing AutoMapper.Internal.Mappers;"), _code.Read("A.cs"));
        Assert.Equal("using AutoMapper;\nclass B { AutoMapper.Internal.TypePair Pair; object ObjectMapper; object C() => ObjectMapper; }\n", _code.Read("B.cs"));
        var once = _code.Snapshot();
        await _code.MoveAsync();
        Assert.Equal(once, _code.Snapshot());
    }

    [Fact]
    public async Task AGlobalUsingCountsAsImported()
    {
        _code.AddProject("App.csproj", Reference("9.0.0"));
        _code.Add("Usings.cs", "global using AutoMapper;\n");
        _code.Add("A.cs", "// header\nclass A { TypePair Pair; }\n");

        await _code.MoveAsync();

        Assert.Equal("// header\nusing AutoMapper.Internal;\nclass A { TypePair Pair; }\n", _code.Read("A.cs"));
    }

    [Theory]
    [InlineData("11.0.1", "using AutoMapper;\nclass A { TypePair Pair; }\n")]
    [InlineData("10.1.1", "using Other;\nclass A { TypePair Pair; }\n")]
    public async Task SourceThatNeedsNothingIsLeftAsItIs(string version, string source)
    {
        _code.AddProject("App.csproj", Reference(version));
        _code.Add("A.cs", source);

        await _code.MoveAsync();

        Assert.Equal(source, _code.Read("A.cs"));
    }

    [Theory]
    [InlineData("AutoMapper", "10.1.1", "cfg.Advanced.BeforeSeal(p => { });", "BeforeSeal at A.cs:1")]
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", "8.1.1", "cfg.Advanced.BeforeSeal(p => { });", "BeforeSeal at A.cs:1")]
    [InlineData("AutoMapper", "9.0.0", "using AutoMapper.QueryableExtensions; class B : IExpressionBinder { }", "IExpressionBinder at A.cs:1")]
    [InlineData("AutoMapper", "8.0.0", "cfg.CreateMissingTypeMaps = false;", "CreateMissingTypeMaps at A.cs:1")]
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", "6.1.1", "Mapper.Initialize(c => { });", "Mapper.Initialize at A.cs:1")]
    [InlineData("AutoMapper", "9.0.0", "class M : IObjectMapper { public Expression MapExpression(IConfigurationProvider a, ProfileMap b, IMemberMap c, Expression d, Expression e, Expression f) => d; }", "A.cs:1")]
    public async Task ACallTheDropInDoesNotHaveIsRefusedWithItsPlace(string id, string version, string code, string expected)
    {
        _code.AddProject("App.csproj", Reference(version, id));
        _code.Add("A.cs", code);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains(expected, Assert.Single(result.Refusals).What);
        Assert.Equal(code, _code.Read("A.cs"));
    }

    [Theory]
    [InlineData("AutoMapper", "11.0.1", "other.BeforeSeal(p => { });")]
    [InlineData("AutoMapper", "9.0.0", "class B : IExpressionBinder { }")]
    [InlineData("AutoMapper", "9.0.0", "cfg.Initialize = 1; class M : IObjectMapper { public object MapExpression(object a) => a; }")]
    public async Task TheSameNameInOtherCodeIsNoObstacle(string id, string version, string code)
    {
        _code.AddProject("App.csproj", Reference(version, id));
        _code.Add("A.cs", code);

        Assert.Equal(ExitCodes.Done, (await _code.MoveAsync()).ExitCode);
    }

    [Theory]
    [InlineData("8.0.0", true)]
    [InlineData("9.0.0", false)]
    public async Task MapsMadeOnDemandAreMentionedForTheVersionsThatMadeThem(string version, bool mentioned)
    {
        _code.AddProject("App.csproj", Reference(version));

        var result = await _code.MoveAsync();

        Assert.Equal(mentioned, result.Findings.Any(f => f.Kind == "Note" && f.What.Contains("a pair without a CreateMap now throws")));
    }
}
