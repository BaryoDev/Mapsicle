namespace Mapsicle.Migrate.Tests;

/// <summary>The packages made for AutoMapper that the drop-in contains, so the move replaces them too.</summary>
public sealed class CompanionPackageTests : IDisposable
{
    private const string New = Codebase.New;
    private const string OldPair = "using AutoMapper;\nclass A { TypePair Pair; }\n";
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    [Theory]
    [InlineData("AutoMapper.Collection", "9.0.0")]
    [InlineData("AutoMapper.Extensions.ExpressionMapping", "6.0.4")]
    [InlineData("AutoMapper.Extensions.EnumMapping", "3.2.0")]
    public async Task ACompanionNextToAutoMapperBecomesTheOneReference(string id, string version)
    {
        _code.AddPackage(id, version, "AutoMapper");
        _code.AddProject("App.csproj", $"<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />\n    <PackageReference Include=\"{id}\" Version=\"{version}\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains($"<PackageReference Include=\"{New}\" Version=\"{Codebase.Version}\" />", _code.Read("App.csproj"));
        Assert.DoesNotContain("AutoMapper", _code.Read("App.csproj"));
    }

    /// <summary>The project never names AutoMapper, so which version its code was written for follows from the companion's.</summary>
    [Theory]
    [InlineData("AutoMapper.Collection", "7.0.1", "8.0.0")]
    [InlineData("AutoMapper.Extensions.ExpressionMapping", "4.1.5", "5.1.0")]
    [InlineData("AutoMapper.Extensions.EnumMapping", "1.1.0", "2.0.1")]
    public async Task ACompanionAloneMovesAndItsVersionSaysWhatTheCodeNeeds(string id, string forVersion10, string forVersion11)
    {
        _code.AddPackage(id, forVersion10, "AutoMapper").AddPackage(id, forVersion11, "AutoMapper");
        _code.AddProject("Old/Old.csproj", $"<PackageReference Include=\"{id}\" Version=\"{forVersion10}\" />").Add("Old/A.cs", OldPair);
        _code.AddProject("New/New.csproj", $"<PackageReference Include=\"{id}\" Version=\"{forVersion11}\" />").Add("New/A.cs", OldPair);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains(New, _code.Read("Old/Old.csproj"));
        Assert.Contains(New, _code.Read("New/New.csproj"));
        Assert.Contains("using AutoMapper.Internal;", _code.Read("Old/A.cs"));
        Assert.Equal(OldPair, _code.Read("New/A.cs"));
    }
}
