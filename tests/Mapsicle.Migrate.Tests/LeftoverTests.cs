namespace Mapsicle.Migrate.Tests;

/// <summary>
/// The command said it was done while a package still brought the old library in. A project in that
/// state is refused by name, whether or not anything in it could be moved.
/// </summary>
public sealed class LeftoverTests : IDisposable
{
    private const string New = Codebase.New;
    private const string Plain = "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />";
    private const string Framework = "<PackageReference Include=\"Framework.Web\" Version=\"1.0.0\" />";
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    private void AddFramework() => _code.AddPackage("Framework.Web", "1.0.0", "Framework.Mapping").AddRestoredDependency("Framework.Mapping", "AutoMapper", "11.0.1");

    [Fact]
    public async Task AProjectThatGetsTheLibraryOnlyFromAPackageIsRefusedWhileAnotherMoves()
    {
        AddFramework();
        _code.AddProject("Control/Control.csproj", Plain);
        _code.AddProject("Web/Web.csproj", Framework);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains(New, _code.Read("Control/Control.csproj"));
        var refusal = Assert.Single(result.Refusals);
        Assert.Equal("Web/Web.csproj", refusal.Where);
        Assert.Contains("Framework.Web -> Framework.Mapping -> AutoMapper", refusal.What);
    }

    [Fact]
    public async Task NothingToMoveIsNotTheAnswerWhenAPackageBringsTheLibrary()
    {
        AddFramework();
        _code.AddProject("Web/Web.csproj", Framework);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.DoesNotContain("Nothing to move", result.Output);
        Assert.Contains("Framework.Web -> Framework.Mapping -> AutoMapper", Assert.Single(result.Refusals).What);
    }

    [Fact]
    public async Task ARestoredGraphNamesTheChainTheVersionAndEveryProjectItReaches()
    {
        _code.AddProject("Control/Control.csproj", Plain);
        _code.AddProject("Web/Web.csproj", Framework);
        _code.AddProject("Web.Tests/Web.Tests.csproj", "<ProjectReference Include=\"../Web/Web.csproj\" />");
        (string, string[])[] packages = [("Framework.Web/1.0.0", ["Framework.Mapping/1.0.0"]), ("Framework.Mapping/1.0.0", ["AutoMapper/11.0.1"]), ("AutoMapper/11.0.1", [])];
        _code.AddRestore("Web/Web.csproj", ["Framework.Web/1.0.0"], packages);
        _code.AddRestore("Web.Tests/Web.Tests.csproj", ["Web/Web.csproj"], [("Web/Web.csproj", ["Framework.Web/1.0.0"]), .. packages]);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        var refusal = Assert.Single(result.Refusals);
        Assert.Equal("Web/Web.csproj", refusal.Where);
        Assert.Contains("AutoMapper 11.0.1", refusal.What);
        Assert.Contains("Framework.Web -> Framework.Mapping -> AutoMapper", refusal.What);
        Assert.Contains("Web.Tests/Web.Tests.csproj", refusal.What);
    }

    [Fact]
    public async Task AReferenceInAFileTheToolCannotSeeIsRefused()
    {
        _code.AddProject("Control/Control.csproj", Plain);
        _code.AddProject("Hidden/Hidden.csproj", "");
        _code.AddRestore("Hidden/Hidden.csproj", ["AutoMapper/12.0.1"], ("AutoMapper/12.0.1", []));

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Equal("Hidden/Hidden.csproj", Assert.Single(result.Refusals).Where);
    }

    /// <summary>The restore from before the move still lists the old package. That is not a leftover.</summary>
    [Fact]
    public async Task ACleanMoveOfARestoredCodebaseIsDone()
    {
        _code.AddProject("App/App.csproj", Plain);
        _code.AddProject("App.Tests/App.Tests.csproj", "<ProjectReference Include=\"../App/App.csproj\" />");
        _code.AddRestore("App/App.csproj", ["AutoMapper/12.0.1"], ("AutoMapper/12.0.1", []));
        _code.AddRestore("App.Tests/App.Tests.csproj", ["App/App.csproj"], ("App/App.csproj", ["AutoMapper/12.0.1"]), ("AutoMapper/12.0.1", []));

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Empty(result.Refusals);
        Assert.Contains(New, _code.Read("App/App.csproj"));
    }

    /// <summary>Without a build in between, the last restore is older than the files and still names the old package.</summary>
    [Fact]
    public async Task ASecondRunBeforeTheNextRestoreFindsNothing()
    {
        await ACleanMoveOfARestoredCodebaseIsDone();
        File.SetLastWriteTimeUtc(Path.Combine(_code.Root, "App/App.csproj"), DateTime.UtcNow.AddMinutes(1));

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains("Nothing to move", result.Output);
    }

    [Fact]
    public async Task ADryRunSaysTheSame()
    {
        AddFramework();
        _code.AddProject("Control/Control.csproj", Plain);
        _code.AddProject("Web/Web.csproj", Framework);

        var result = await _code.MoveAsync("--dry-run");

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Equal("Web/Web.csproj", Assert.Single(result.Refusals).Where);
        Assert.DoesNotContain(New, _code.Read("Control/Control.csproj"));
    }

    [Theory]
    [InlineData("12.4.1", ExitCodes.Done)]
    [InlineData("13.0.0", ExitCodes.Refused)]
    public async Task AFreeVersionAPackageBringsIsNoLeftoverAndAChargedOneIs(string brought, int expected)
    {
        _code.AddProject("Web/Web.csproj", Framework);
        _code.AddRestore("Web/Web.csproj", ["Framework.Web/1.0.0"], ("Framework.Web/1.0.0", [$"MediatR/{brought}"]), ($"MediatR/{brought}", []));

        Assert.Equal(expected, (await _code.MoveAsync()).ExitCode);
    }

    [Fact]
    public async Task ALibraryThatWasNotAskedAboutIsNotReported()
    {
        AddFramework();
        _code.AddProject("Web/Web.csproj", Framework);

        Assert.Equal(ExitCodes.Done, (await _code.MoveAsync("--only", "mediatr")).ExitCode);
    }
}
