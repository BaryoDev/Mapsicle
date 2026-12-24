using Mapsicle.Migrate.Moves;

namespace Mapsicle.Migrate.Tests;

/// <summary>MediatR, MassTransit, FluentAssertions and EPPlus: which versions move, where to, and what is refused.</summary>
public sealed class PaidLibraryTests : IDisposable
{
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    private static string Reference(string id, string version) => $"<PackageReference Include=\"{id}\" Version=\"{version}\" />";

    [Theory]
    [InlineData("MediatR", "13.0.0", "MediatR", MediatRMove.FreeVersion)]
    [InlineData("MediatR", "15.0.0", "MediatR", MediatRMove.FreeVersion)]
    [InlineData("MassTransit", "9.0.0", "MassTransit", MassTransitMove.FreeVersion)]
    [InlineData("MassTransit.RabbitMQ", "9.3.1", "MassTransit.RabbitMQ", MassTransitMove.FreeVersion)]
    [InlineData("FluentAssertions", "8.0.0", "AwesomeAssertions", "8.2.0")]
    [InlineData("FluentAssertions.Json", "8.0.0", "AwesomeAssertions.Json", "8.0.0")]
    public async Task AChargedVersionMoves(string id, string version, string newId, string newVersion)
    {
        _code.AddProject("App.csproj", Reference(id, version));

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains(Reference(newId, newVersion), _code.Read("App.csproj"));

        var once = _code.Snapshot();
        await _code.MoveAsync();
        Assert.Equal(once, _code.Snapshot());
    }

    [Theory]
    [InlineData("MediatR", "12.4.1")]
    [InlineData("MassTransit", "8.3.0")]
    [InlineData("FluentAssertions", "7.2.0")]
    [InlineData("FluentAssertions", "6.12.0")]
    [InlineData("FluentAssertions", "7.*")]
    [InlineData("EPPlus", "4.5.3.3")]
    public async Task AFreeVersionIsLeftAloneAndSaidSo(string id, string version)
    {
        _code.AddProject("App.csproj", Reference(id, version));
        var before = _code.Snapshot();

        var result = await _code.MoveAsync();

        Assert.Equal(before, _code.Snapshot());
        Assert.Equal(ExitCodes.Done, result.ExitCode);
        var finding = Assert.Single(result.Findings);
        Assert.Equal(("LeftAlone", "App.csproj"), (finding.Kind, finding.Where));
        Assert.StartsWith($"{id} {version}: ", finding.What);
    }

    [Fact]
    public async Task AllMovesTheFreeFluentAssertions7ToItsFreeForkAndNotVersion6()
    {
        _code.AddProject("A/A.csproj", Reference("FluentAssertions", "7.2.0"));
        _code.AddProject("B/B.csproj", Reference("FluentAssertions", "6.12.0"));

        await _code.MoveAsync("--all");

        Assert.Contains(Reference("AwesomeAssertions", "7.2.1"), _code.Read("A/A.csproj"));
        Assert.Contains(Reference("FluentAssertions", "6.12.0"), _code.Read("B/B.csproj"));
    }

    [Fact]
    public async Task OnlyTheLibrariesAskedForMove()
    {
        _code.AddProject("App.csproj", Reference("MediatR", "13.0.0") + Reference("FluentAssertions", "8.0.0"));

        await _code.MoveAsync("--only", "mediatr");

        Assert.Contains(Reference("MediatR", MediatRMove.FreeVersion), _code.Read("App.csproj"));
        Assert.Contains(Reference("FluentAssertions", "8.0.0"), _code.Read("App.csproj"));
    }

    [Fact]
    public async Task OnlyTheChargedConditionOfACentralFileChanges()
    {
        _code.Add("Directory.Packages.props", """
            <Project>
              <ItemGroup Condition="'$(Old)' == 'true'">
                <PackageVersion Include="MediatR" Version="11.1.0" />
              </ItemGroup>
              <ItemGroup Condition="'$(Old)' != 'true'">
                <PackageVersion Include="MediatR" Version="13.0.0" />
              </ItemGroup>
            </Project>
            """);
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"MediatR\" />");
        var before = _code.Read("Directory.Packages.props");

        await _code.MoveAsync();

        Assert.Equal(before.Replace("13.0.0", MediatRMove.FreeVersion), _code.Read("Directory.Packages.props"));
    }

    [Fact]
    public async Task ALicenceStatementGoesAndNothingAroundItChanges()
    {
        _code.AddProject("App.csproj", Reference("MediatR", "13.0.0") + Reference("MassTransit", "9.0.0") + Reference("FluentAssertions", "8.2.0"));
        _code.Add("Startup.cs", """
            services.AddMediatR(cfg =>
            {
                cfg.LicenseKey = configuration["MediatR"]; // paid
                cfg.RegisterServicesFromAssemblyContaining<Program>();
            });
            services.AddMediatR(cfg => cfg.LicenseKey = "abc");
            services.AddMassTransit(x => x.UsingInMemory((context, cfg) =>
            {
                cfg.SetLicense("abc");
                cfg.ConfigureEndpoints(context);
            }));
            License.Accepted = true;
            other.LicenseKey = "kept, it belongs to something else";
            """);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Equal("""
            services.AddMediatR(cfg =>
            {
                // paid
                cfg.RegisterServicesFromAssemblyContaining<Program>();
            });
            services.AddMediatR(cfg => { });
            services.AddMassTransit(x => x.UsingInMemory((context, cfg) =>
            {
                cfg.ConfigureEndpoints(context);
            }));
            other.LicenseKey = "kept, it belongs to something else";
            """, _code.Read("Startup.cs"));
        Assert.DoesNotContain("abc", result.Output);
    }

    [Fact]
    public async Task ALicenceInsideALargerExpressionIsRefused()
    {
        _code.AddProject("App.csproj", Reference("MediatR", "13.0.0"));
        _code.Add("Startup.cs", "var c = new MediatRServiceConfiguration { LicenseKey = \"abc\", Lifetime = 1 };");
        var before = _code.Snapshot();

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Equal(before, _code.Snapshot());
        Assert.Contains("Startup.cs:1", Assert.Single(result.Refusals).What);
    }

    [Theory]
    [InlineData("MediatR", "14.3.0", "cfg.OpenBehaviorClosingStrategy = x;", "OpenBehaviorClosingStrategy at Code.cs:1")]
    [InlineData("MassTransit", "9.3.1", "x.AddMessageRoute<A>(u);", "AddMessageRoute at Code.cs:1")]
    [InlineData("FluentAssertions", "8.12.1", "uri.Should().HaveHost(\"a\");", "HaveHost at Code.cs:1")]
    [InlineData("FluentAssertions", "8.12.1", "a.Should().BeEquivalentTo(b, o => o.WithStrictTyping());", "WithStrictTyping at Code.cs:1")]
    public async Task AMemberTheFreeVersionLacksIsRefusedWithItsPlace(string id, string version, string code, string expected)
    {
        _code.AddProject("App.csproj", Reference(id, version));
        _code.Add("Code.cs", code);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains(expected, Assert.Single(result.Refusals).What);
        Assert.Contains(Reference(id, version), _code.Read("App.csproj"));
    }

    [Fact]
    public async Task ANameThatOnlyLooksLikeAnAssertionIsNoObstacle()
    {
        _code.AddProject("App.csproj", Reference("FluentAssertions", "8.0.0"));
        _code.Add("Code.cs", "routes.HavePath(\"a\"); value.Should().Be(1);");

        Assert.Equal(ExitCodes.Done, (await _code.MoveAsync()).ExitCode);
    }

    [Fact]
    public async Task ADependencyOnTheChargedVersionIsAnObstacleAndOneOnTheFreeVersionIsNot()
    {
        _code.AddRestoredDependency("Needs.Paid", "MediatR", "13.0.0").AddRestoredDependency("Needs.Free", "MediatR", "12.0.0");
        _code.AddProject("Paid/Paid.csproj", Reference("MediatR", "13.0.0") + Reference("Needs.Paid", "1.0.0"));
        _code.AddProject("Free/Free.csproj", Reference("MediatR", "13.0.0") + Reference("Needs.Free", "1.0.0"));

        var result = await _code.MoveAsync();

        Assert.Equal("Paid/Paid.csproj", Assert.Single(result.Refusals).Where);
        Assert.Contains(Reference("MediatR", MediatRMove.FreeVersion), _code.Read("Free/Free.csproj"));
    }

    [Fact]
    public async Task TwoFluentAssertionsVersionsInOneTestClosureAreRefused()
    {
        _code.AddProject("Old/Old.csproj", Reference("FluentAssertions", "6.12.0"));
        _code.AddProject("New/New.csproj", Reference("FluentAssertions", "8.0.0") + "<ProjectReference Include=\"../Old/Old.csproj\" />");

        var result = await _code.MoveAsync();

        Assert.Equal(["New/New.csproj", "Old/Old.csproj"], result.Refusals.Select(r => r.Where).Order());
    }

    [Fact]
    public async Task AMassTransitPackageWithoutAFreeReleaseIsRefused()
    {
        _code.AddProject("App.csproj", Reference("MassTransit", "9.0.0") + Reference("MassTransit.BrandNew", "9.0.0"));

        var result = await _code.MoveAsync();

        Assert.Contains("MassTransit.BrandNew was not published at 8.5.13", Assert.Single(result.Refusals).What);
    }

    [Fact]
    public async Task AMassTransitStoreGetsAWarningAboutItsData()
    {
        _code.AddProject("App.csproj", Reference("MassTransit.EntityFrameworkCore", "9.0.0"));

        var result = await _code.MoveAsync();

        Assert.Contains(result.Findings, f => f.Kind == "Note" && f.What.Contains("keeps state in a database"));
    }

    [Fact]
    public async Task EpplusIsRefusedWithEachLineThatUsesItEvenInAProjectThatOnlyReferencesTheOther()
    {
        _code.AddProject("Core/Core.csproj", Reference("EPPlus", "7.0.0"));
        _code.AddProject("Web/Web.csproj", "<ProjectReference Include=\"../Core/Core.csproj\" />");
        _code.Add("Web/Export.cs", """
            using System;
            using OfficeOpenXml;
            class Export
            {
                byte[] Go(string text)
                {
                    using var package = new ExcelPackage();
                    package.Workbook.Worksheets.Add("a").Cells[1, 1].Value = text;
                    return package.GetAsByteArray();
                }
            }
            """);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        var refusal = Assert.Single(result.Refusals);
        Assert.Equal("Core/Core.csproj", refusal.Where);
        Assert.Contains("4 lines to change", refusal.What);
        foreach (var line in new[] { 2, 7, 8, 9 })
            Assert.Contains($"Web/Export.cs:{line} ", refusal.What);
        Assert.Contains(Reference("EPPlus", "7.0.0"), _code.Read("Core/Core.csproj"));
    }

    [Fact]
    public async Task AnEpplusReferenceNothingUsesIsRemoved()
    {
        _code.AddProject("App.csproj", Reference("EPPlus", "7.0.0"));
        _code.Add("Code.cs", "class Cells { }");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.DoesNotContain("EPPlus", _code.Read("App.csproj"));
    }

    [Fact]
    public async Task AnEpplusUseInAViewKeepsTheReference()
    {
        _code.AddProject("App.csproj", Reference("EPPlus", "7.0.0"));
        _code.Add("Views/Index.cshtml", "@using OfficeOpenXml");

        var result = await _code.MoveAsync();

        Assert.Contains("Views/Index.cshtml", Assert.Single(result.Refusals).What);
        Assert.Contains("EPPlus", _code.Read("App.csproj"));
    }

    [Fact]
    public async Task PaidAutoMapperLosesItsLicenceAndItsLoggerFactory()
    {
        _code.AddProject("App.csproj", Reference("AutoMapper", "15.0.1"));
        _code.Add("Startup.cs", """
            services.AddAutoMapper(cfg => cfg.LicenseKey = "abc", typeof(Program));
            var config = new MapperConfiguration(cfg => cfg.CreateMap<A, B>(), loggerFactory);
            """);

        await _code.MoveAsync();

        Assert.Equal("""
            services.AddAutoMapper(cfg => { }, typeof(Program));
            var config = new MapperConfiguration(cfg => cfg.CreateMap<A, B>());
            """, _code.Read("Startup.cs"));
    }
}
