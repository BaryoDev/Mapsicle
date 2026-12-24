using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Mapsicle.Migrate.Tests;

/// <summary>Where the answer to "does this package bring the old one back" is read from.</summary>
public sealed class PackageFeedTests : IDisposable
{
    private const string Nuspec = "<package><metadata><id>x</id><version>1.0.0</version><dependencies>{0}</dependencies></metadata></package>";
    private const string OnAutoMapper = "<dependency id=\"AutoMapper\" version=\"10.1.1\" />";

    private readonly Codebase _code = new();
    private readonly HttpListener _feed;
    private readonly Dictionary<string, string> _pages = [];
    private readonly List<string> _asked = [];
    private readonly Dictionary<string, int> _failures = [];
    private readonly string _address;

    public PackageFeedTests()
    {
        (_feed, _address) = Listen();
        _pages["/v3/index.json"] = $$"""{"version":"3.0.0","resources":[{"@id":"{{_address}}search","@type":"SearchQueryService"},{"@id":"{{_address}}flat","@type":"PackageBaseAddress/3.0.0"}]}""";
        _ = ServeAsync();
    }

    private static (HttpListener, string) Listen()
    {
        for (var attempt = 1; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/";
            probe.Stop();
            var feed = new HttpListener();
            feed.Prefixes.Add(address);
            try
            {
                feed.Start();
                return (feed, address);
            }
            // Another test run can take the port between the two lines above.
            catch (HttpListenerException) when (attempt < 5)
            {
            }
        }
    }

    public void Dispose()
    {
        _feed.Close();
        _code.Dispose();
    }

    private async Task ServeAsync()
    {
        while (_feed.IsListening)
        {
            HttpListenerContext request;
            try
            {
                request = await _feed.GetContextAsync();
            }
            catch (Exception error) when (error is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            var path = request.Request.Url!.AbsolutePath;
            _asked.Add(path);
            if (_failures.GetValueOrDefault(path) > 0)
            {
                _failures[path]--;
                request.Response.StatusCode = 503;
            }
            else if (_pages.TryGetValue(path, out var page))
                request.Response.OutputStream.Write(Encoding.UTF8.GetBytes(page));
            else
                request.Response.StatusCode = 404;
            request.Response.Close();
        }
    }

    private void Publish(string id, string version, string dependencies = "")
    {
        _pages[$"/flat/{id}/{version}/{id}.nuspec"] = string.Format(Nuspec, dependencies);
        _pages[$"/flat/{id}/index.json"] = _pages.TryGetValue($"/flat/{id}/index.json", out var index)
            ? index.Replace("]", $",\"{version}\"]")
            : $$"""{"versions":["{{version}}"]}""";
    }

    private void AddProject(string version) => _code.AddProject("App.csproj",
        $"<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" /><PackageReference Include=\"Mapsicle.Tests.OnlyInThisFeed\" Version=\"{version}\" />");

    [Fact]
    public async Task AnHttpFeedIsReadThroughItsServiceIndex()
    {
        Publish("mapsicle.tests.onlyinthisfeed", "2.1.0", OnAutoMapper);
        AddProject("2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains("Replace or remove Mapsicle.Tests.OnlyInThisFeed first.", Assert.Single(result.Refusals).What);
        Assert.Contains("/v3/index.json", _asked);
    }

    [Fact]
    public async Task ANewerReleaseWithoutTheOldPackageIsNamedAsTheWayOut()
    {
        Publish("mapsicle.tests.onlyinthisfeed", "2.0.0", OnAutoMapper);
        Publish("mapsicle.tests.onlyinthisfeed", "3.0.0");
        AddProject("2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Contains("Mapsicle.Tests.OnlyInThisFeed 3.0.0 no longer needs it, so upgrade Mapsicle.Tests.OnlyInThisFeed first.", Assert.Single(result.Refusals).What);
    }

    /// <summary>The report said the old package "would come back beside the new one", in a project that never gets the new one.</summary>
    [Fact]
    public async Task AProjectThatOnlyGetsTheOldPackageFromAnotherOneIsReportedAndTheRestMoves()
    {
        Publish("mapsicle.tests.onlyinthisfeed", "2.0.0", OnAutoMapper);
        _code.AddProject("Identity/Identity.csproj", "<PackageReference Include=\"Mapsicle.Tests.OnlyInThisFeed\" Version=\"2.0.0\" />");
        _code.AddProject("Posts/Posts.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains("Mapsicle.Compat", _code.Read("Posts/Posts.csproj"));
        var refusal = Assert.Single(result.Refusals);
        Assert.Equal("Identity/Identity.csproj", refusal.Where);
        Assert.StartsWith("still gets AutoMapper after the move.", refusal.What);
        Assert.Contains("so this project would still get the old package.", refusal.What);
    }

    [Fact]
    public async Task APackageOnTheFeedThatDoesNotNeedTheOldOneIsNoObstacle()
    {
        Publish("mapsicle.tests.onlyinthisfeed", "2.0.0");
        AddProject("2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.DoesNotContain(result.Findings, f => f.Kind == "Note");
    }

    [Fact]
    public async Task AFeedThatFailsForAMomentIsAskedAgain()
    {
        Publish("mapsicle.tests.onlyinthisfeed", "2.0.0", OnAutoMapper);
        _failures["/flat/mapsicle.tests.onlyinthisfeed/2.0.0/mapsicle.tests.onlyinthisfeed.nuspec"] = 2;
        AddProject("2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains("Mapsicle.Tests.OnlyInThisFeed -> AutoMapper", Assert.Single(result.Refusals).What);
    }

    [Fact]
    public async Task AFeedThatDoesNotHaveAPackageIsNotAskedAgain()
    {
        AddProject("2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address + "v3/index.json");

        Assert.Single(result.Findings, f => f.Kind == "Note" && f.Where == "Mapsicle.Tests.OnlyInThisFeed 2.0.0");
        Assert.Single(_asked, p => p.EndsWith("onlyinthisfeed.nuspec"));
    }

    [Fact]
    public async Task APackageThatCannotBeReadIsNotedOnceWithTheProjectsThatHaveIt()
    {
        foreach (var name in new[] { "B", "A" })
            _code.AddProject($"{name}/{name}.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" /><PackageReference Include=\"MediatR\" Version=\"13.0.0\" /><PackageReference Include=\"Nowhere\" Version=\"1.0.0\" />");
        _code.AddProject("C/C.csproj", "<PackageReference Include=\"Nowhere\" Version=\"2.0.0\" />");

        var notes = (await _code.MoveAsync()).Findings.Where(f => f.Kind == "Note" && f.Where.StartsWith("Nowhere")).ToList();

        Assert.Equal(["Nowhere 1.0.0", "Nowhere 2.0.0"], notes.Select(n => n.Where));
        Assert.EndsWith("Used by A/A.csproj, B/B.csproj.", notes[0].What);
        Assert.EndsWith("Used by C/C.csproj.", notes[1].What);
    }

    [Fact]
    public async Task AFeedThatCannotBeUsedIsSaidWithoutItsPassword()
    {
        AddProject("2.0.0");
        _code.AddPackage("Mapsicle.Tests.OnlyInThisFeed", "2.0.0");

        var result = await _code.MoveOnlineAsync("--source", _address.Replace("http://", "http://me:secret@") + "wrong.json");

        Assert.Contains(result.Findings, f => f.Where == "--source" && f.What.Contains("wrong.json answered 404"));
        Assert.DoesNotContain("secret", result.Output);
    }

    [Theory]
    [InlineData("obj/project.assets.json", "")]
    [InlineData("artifacts/obj/App/project.assets.json", "")]
    [InlineData("build/App/project.assets.json", "<BaseIntermediateOutputPath>build/$(MSBuildProjectName)/</BaseIntermediateOutputPath>")]
    public async Task ARestoreIsFoundWhereverItWroteItsAssets(string path, string properties)
    {
        _code.Add("Directory.Build.props", "<Project><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>");
        _code.AddProject("App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" /><PackageReference Include=\"Carrier\" Version=\"1.0.0\" />", properties);
        _code.Add(path, """{"targets":{"net8.0":{"Carrier/1.0.0":{"type":"package","dependencies":{"AutoMapper":"10.1.1"}}}}}""");

        var result = await _code.MoveAsync();

        Assert.StartsWith("Carrier depends on it (Carrier -> AutoMapper)", Assert.Single(result.Refusals).What);
    }

    [Fact]
    public async Task AFallbackFolderNamedByARestoreIsRead()
    {
        var fallback = Path.Combine(_code.Packages, "fallback");
        Directory.CreateDirectory(Path.Combine(fallback, "carrier", "1.0.0"));
        File.WriteAllText(Path.Combine(fallback, "carrier", "1.0.0", "carrier.nuspec"), string.Format(Nuspec, OnAutoMapper));
        _code.AddProject("Restored/Restored.csproj", "");
        _code.Add("Restored/obj/project.assets.json", $$"""{ "targets": {}, "packageFolders": { "{{fallback}}": { } } }""");
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" /><PackageReference Include=\"Carrier\" Version=\"1.0.0\" />");

        var result = await _code.MoveAsync();

        Assert.StartsWith("Carrier depends on it", Assert.Single(result.Refusals).What);
    }

    [Fact]
    public async Task MediatRContractsIsPartOfMediatRAndNotAnUnknownExtension()
    {
        _code.AddProject("App.csproj", "<PackageReference Include=\"MediatR\" Version=\"13.0.0\" /><PackageReference Include=\"MediatR.Contracts\" Version=\"2.0.1\" />");
        _code.AddProject("Other/Other.csproj", "<PackageReference Include=\"MediatR\" Version=\"13.0.0\" /><PackageReference Include=\"MediatR.Extras\" Version=\"2.0.1\" />");

        var result = await _code.MoveAsync();

        Assert.Equal("Other/Other.csproj", Assert.Single(result.Refusals).Where);
        Assert.Contains("MediatR.Extras looks like an extension", result.Refusals.Single().What);
    }
}
