namespace Mapsicle.Migrate.Tests;

/// <summary>
/// The whole command against a sample that uses the real AutoMapper package: its tests run, the code
/// moves, and its tests run again. These build and restore, so CI runs them in a job of their own.
/// </summary>
[Trait("Category", "EndToEnd")]
public sealed class EndToEndTests(Feed feed) : IClassFixture<Feed>, IDisposable
{
    private readonly Codebase _code = new();

    public void Dispose() => _code.Dispose();

    private void AddSample()
    {
        var shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        Directory.CreateDirectory(shared);
        _code.Add("nuget.config", $"""
            <configuration>
              <config><add key="globalPackagesFolder" value="{feed.PackagesFolder}" /></config>
              <fallbackPackageFolders><clear /><add key="shared" value="{shared}" /></fallbackPackageFolders>
            </configuration>
            """);
        _code.Add(".gitignore", "bin/\nobj/\n");
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />");
        _code.Add("App/Orders.cs", """
            using AutoMapper;
            namespace App;
            public class Order { public int Id { get; set; } public string? Name { get; set; } }
            public class OrderDto { public int Id { get; set; } public string? Name { get; set; } }
            public static class Orders
            {
                static readonly IMapper Mapper = new MapperConfiguration(c => c.CreateMap<Order, OrderDto>()).CreateMapper();
                public static OrderDto ToDto(Order order) => Mapper.Map<OrderDto>(order);
            }
            """);
        _code.AddProject("App.Tests/App.Tests.csproj", """
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                <ProjectReference Include="../App/App.csproj" />
            """);
        _code.Add("App.Tests/OrderTests.cs", """
            using App; using Xunit;
            public class OrderTests
            {
                [Fact] public void KeepsTheId() => Assert.Equal(7, Orders.ToDto(new Order { Id = 7 }).Id);
                [Fact] public void KeepsTheName() => Assert.Equal("a", Orders.ToDto(new Order { Name = "a" }).Name);
                [Fact] public void AlreadyFails() => Assert.Fail("before and after");
            }
            """);
    }

    private async Task GitAsync(params string[] arguments)
    {
        var result = await ProcessRunner.RunAsync("git", ["-c", "user.name=t", "-c", "user.email=t@example.com", .. arguments], _code.Root);
        Assert.True(result.ExitCode == 0, result.Output);
    }

    private async Task CommitAsync()
    {
        Directory.Delete(Path.Combine(_code.Root, ".git"));
        await GitAsync("init", "-q");
        await GitAsync("add", "-A");
        await GitAsync("commit", "-q", "-m", "sample");
    }

    private async Task<(int ExitCode, string Output)> RunAsync(params string[] extra)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = await CommandLine.RunAsync([_code.Root, "--source", feed.Folder, .. extra], output, error);
        return (exitCode, output + error.ToString());
    }

    [Fact]
    public async Task ASampleMovesAndItsTestsStillPass()
    {
        AddSample();
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.True(output.Contains("Every test that passed before the move passes after it (2 of 2)."), output);
        Assert.Contains("| After | 2 | 1 |", output);
        Assert.DoesNotContain("the restore used", output);
        Assert.DoesNotContain("None of this is in the files now.", output);
        Assert.Contains($"Include=\"{Destinations.DropInPackage}\" Version=\"{Feed.Working}\"", _code.Read("App/App.csproj"));
    }

    /// <summary>
    /// A web project had no tests and got the mapper through a library that has. It was not built, and
    /// nothing said so.
    /// </summary>
    [Fact]
    public async Task AProjectWithoutTestsThatUsesTheMovedOneIsBuilt()
    {
        AddSample();
        _code.AddProject("Web/Web.csproj", "<ProjectReference Include=\"../App/App.csproj\" />");
        // Only the drop-in has a type by this name, so it is ambiguous after the move and not before.
        _code.Add("Web/Page.cs", """
            using System; using AutoMapper; using Web.Errors;
            namespace Web.Errors { public class MappingTooDeepException : Exception; }
            namespace Web.Pages
            {
                public class Page { public Type Mapper = typeof(IMapper); public Type Error = typeof(MappingTooDeepException); }
            }
            """);
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("Web/Web.csproj does not build or finish after the move: ", output);
        Assert.Contains("CS0104", output);
    }

    /// <summary>The companion package, the version of it for AutoMapper 12, code that needs it and a test of that code.</summary>
    public static TheoryData<string, string, string, string> Companions => new()
    {
        {
            "AutoMapper.Collection", "9.0.0",
            """
            using System.Collections.Generic; using AutoMapper; using AutoMapper.EquivalencyExpression;
            namespace App;
            public static class Merge
            {
                static readonly IMapper Mapper = new MapperConfiguration(c =>
                {
                    c.AddCollectionMappers();
                    c.CreateMap<Order, OrderDto>().EqualityComparison((order, dto) => order.Id == dto.Id);
                }).CreateMapper();
                public static void Into(List<Order> orders, List<OrderDto> dtos) => Mapper.Map(orders, dtos);
            }
            """,
            """
            using System.Collections.Generic; using App; using Xunit;
            public class MergeTests
            {
                [Fact] public void KeepsTheMatchedItem()
                {
                    var kept = new OrderDto { Id = 1 };
                    var dtos = new List<OrderDto> { kept, new() { Id = 2 } };
                    Merge.Into([new() { Id = 1, Name = "a" }], dtos);
                    Assert.Same(kept, Assert.Single(dtos));
                    Assert.Equal("a", kept.Name);
                }
            }
            """
        },
        {
            "AutoMapper.Extensions.EnumMapping", "3.2.0",
            """
            using AutoMapper; using AutoMapper.Extensions.EnumMapping;
            namespace App;
            public enum Stored { New, Sent, Lost }
            public enum Shown { Open, Sent }
            public static class States
            {
                static readonly IMapper Mapper = new MapperConfiguration(c => c.CreateMap<Stored, Shown>()
                    .ConvertUsingEnumMapping(o => o.MapByName().MapValue(Stored.New, Shown.Open).MapValue(Stored.Lost, Shown.Sent))).CreateMapper();
                public static Shown Show(Stored stored) => Mapper.Map<Shown>(stored);
            }
            """,
            """
            using App; using Xunit;
            public class StatesTests
            {
                [Fact] public void EachStateIsShownAsConfigured()
                {
                    Assert.Equal(Shown.Open, States.Show(Stored.New));
                    Assert.Equal(Shown.Sent, States.Show(Stored.Sent));
                    Assert.Equal(Shown.Sent, States.Show(Stored.Lost));
                }
            }
            """
        },
        {
            "AutoMapper.Extensions.ExpressionMapping", "6.0.4",
            """
            using System; using System.Collections.Generic; using System.Linq; using System.Linq.Expressions;
            using AutoMapper; using AutoMapper.Extensions.ExpressionMapping;
            namespace App;
            public static class Search
            {
                static readonly IMapper Mapper = new MapperConfiguration(c =>
                {
                    c.AddExpressionMapping();
                    c.CreateMap<Order, OrderDto>().ReverseMap();
                }).CreateMapper();
                public static int Count(IEnumerable<Order> orders, Expression<Func<OrderDto, bool>> filter)
                    => orders.AsQueryable().Count(Mapper.MapExpression<Expression<Func<Order, bool>>>(filter));
            }
            """,
            """
            using App; using Xunit;
            public class SearchTests
            {
                [Fact] public void AFilterOnTheDtoRunsOnTheOrders()
                    => Assert.Equal(1, Search.Count([new() { Id = 1 }, new() { Id = 2 }], dto => dto.Id > 1));
            }
            """
        },
    };

    [Theory]
    [MemberData(nameof(Companions))]
    public async Task ACompanionPackageMovesWithTheCodeThatUsesIt(string id, string version, string code, string test)
    {
        AddSample();
        _code.AddProject("App/App.csproj", $"<PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" />\n    <PackageReference Include=\"{id}\" Version=\"{version}\" />");
        _code.Add("App/Companion.cs", code);
        _code.Add("App.Tests/CompanionTests.cs", test);
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.True(output.Contains("Every test that passed before the move passes after it (3 of 3)."), output);
        Assert.DoesNotContain("AutoMapper", _code.Read("App/App.csproj"));
    }

    /// <summary>
    /// The tests pass and the old package is still there, brought by a framework that two of the
    /// projects use. The command said it was done, and exited with 0.
    /// </summary>
    [Fact]
    public async Task ACodebaseWhereAFrameworkStillBringsTheOldPackageIsNotDone()
    {
        AddSample();
        AddFrameworkUser();
        var restored = await ProcessRunner.RunAsync("dotnet", ["restore", Path.Combine(_code.Root, "Web.Tests/Web.Tests.csproj"), $"-p:RestoreAdditionalProjectSources={feed.Folder}"], _code.Root);
        Assert.True(restored.ExitCode == 0, restored.Output);
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Refused, output);
        Assert.True(output.Contains("Every test that passed before the move passes after it (2 of 2)."), output);
        Assert.Contains("Acme.Framework.Web -> Acme.Framework.Mapping -> AutoMapper", output);
        Assert.Contains("AutoMapper 11.0.1", output);
        Assert.Contains("Web.Tests/Web.Tests.csproj gets it from this project", output);
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/App.csproj"));
    }

    /// <summary>The reference stands in a file whose name says nothing about MSBuild, so only the restore after the move shows it.</summary>
    [Fact]
    public async Task AReferenceOnlyTheRestoreShowsIsNotASuccess()
    {
        AddSample();
        _code.Add("App.Tests/more.items", "<Project><ItemGroup><PackageReference Include=\"AutoMapper\" Version=\"12.0.1\" /></ItemGroup></Project>");
        _code.Add("App.Tests/App.Tests.csproj", _code.Read("App.Tests/App.Tests.csproj").Replace("</Project>", "  <Import Project=\"more.items\" />\n</Project>"));
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Refused, output);
        Assert.Contains("AutoMapper 12.0.1 is a reference of its own, in a file this tool did not read", output);
    }

    /// <summary>
    /// AutoMapper's registration package brought System.ComponentModel.Annotations to .NET Standard, under
    /// a name the code never writes. The project stopped compiling once that package was gone.
    /// </summary>
    [Fact]
    public async Task AStandardLibraryKeepsTheAnnotationsOnlyTheOldPackagesBrought()
    {
        AddSample();
        _code.AddProject("App/App.csproj", "<PackageReference Include=\"AutoMapper\" Version=\"10.1.1\" />\n    <PackageReference Include=\"AutoMapper.Extensions.Microsoft.DependencyInjection\" Version=\"8.1.0\" />", "<LangVersion>latest</LangVersion>");
        _code.Add("App/App.csproj", _code.Read("App/App.csproj").Replace("net8.0", "netstandard2.1"));
        _code.Add("App/Login.cs", "using System.ComponentModel.DataAnnotations; namespace App; public class Login { [Required] public string? Name { get; set; } }");
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.Contains("Include=\"System.ComponentModel.Annotations\"", _code.Read("App/App.csproj"));
        Assert.Single(_code.Read("App/App.csproj").Split('\n'), l => l.Contains("PackageReference") && !l.Contains(Destinations.DropInPackage));
    }

    private void AddFrameworkUser()
    {
        _code.AddProject("Web/Web.csproj", $"<PackageReference Include=\"{Feed.Framework}\" Version=\"1.0.0\" />");
        _code.Add("Web/Page.cs", "namespace Web; public static class Page { public static int Size => 10; }");
        _code.AddProject("Web.Tests/Web.Tests.csproj", """
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                <ProjectReference Include="../Web/Web.csproj" />
            """);
        _code.Add("Web.Tests/PageTests.cs", "public class PageTests { [Xunit.Fact] public void HasASize() => Xunit.Assert.Equal(10, Web.Page.Size); }");
    }

    /// <summary>Shapes of versions 9 and 10 that later versions moved: a type in another namespace, a member that became Internal().</summary>
    [Fact]
    public async Task CodeWrittenForVersion10MovesAndItsTestsStillPass()
    {
        AddSample();
        _code.AddProject("App/App.csproj", """
            <PackageReference Include="AutoMapper.Extensions.Microsoft.DependencyInjection" Version="8.1.1" />
                <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="8.0.0" />
            """);
        _code.Add("App/Orders.cs", """
            using System; using System.Linq;
            using AutoMapper;
            using AutoMapper.QueryableExtensions;
            using AutoMapper.Configuration;
            using Microsoft.Extensions.DependencyInjection;
            namespace App;
            public class Order { public int Id { get; set; } public string? Name { get; set; } }
            public class OrderDto { public int Id { get; set; } public string? Name { get; set; } [IgnoreMap] public string? Secret { get; set; } }
            public class Upper : IValueResolver<Order, OrderDto, string?>
            {
                public string? Resolve(Order source, OrderDto destination, string? member, ResolutionContext context) => source.Name?.ToUpperInvariant();
            }
            public class OrderProfile : Profile
            {
                public OrderProfile() => CreateMap<Order, OrderDto>().ForMember(d => d.Name, o => o.MapFrom<Upper>());
            }
            public class TicksToText : ObjectMapper<TimeSpan, string>
            {
                public override bool IsMatch(TypePair pair) => pair.SourceType == typeof(TimeSpan) && pair.DestinationType == typeof(string);
                public override string Map(TimeSpan source, string destination, Type sourceType, Type destinationType, ResolutionContext context) => source.Ticks.ToString();
            }
            public static class Orders
            {
                static readonly IMapper Mapper = new ServiceCollection().AddAutoMapper(typeof(OrderProfile)).BuildServiceProvider().GetRequiredService<IMapper>();
                static readonly IMapper Projector = new MapperConfiguration(c =>
                {
                    c.CreateMap<Order, OrderDto>();
                    c.Mappers.Insert(0, new TicksToText());
                }).CreateMapper();
                public static OrderDto ToDto(Order order) => Mapper.Map<OrderDto>(order);
                public static OrderDto Project(Order order) => new[] { order }.AsQueryable().ProjectTo<OrderDto>(Projector.ConfigurationProvider).Single();
                public static string Ticks(TimeSpan time) => Projector.Map<string>(time);
                public static int Maps() => Projector.ConfigurationProvider.GetAllTypeMaps().Length;
                public static void Check(string profile) => Projector.ConfigurationProvider.AssertConfigurationIsValid(profile);
            }
            """);
        _code.Add("App.Tests/OrderTests.cs", """
            using System; using App; using Xunit;
            public class OrderTests
            {
                [Fact] public void Resolves() => Assert.Equal("A", Orders.ToDto(new Order { Name = "a" }).Name);
                [Fact] public void Projects() => Assert.Equal("a", Orders.Project(new Order { Name = "a" }).Name);
                [Fact] public void UsesItsOwnMapper() => Assert.Equal("5", Orders.Ticks(new TimeSpan(5)));
                [Fact] public void ListsItsMaps() => Assert.Equal(1, Orders.Maps());
                [Fact] public void ChecksAProfile() => Assert.Throws<ArgumentOutOfRangeException>(() => Orders.Check("none"));
            }
            """);
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.True(output.Contains("Every test that passed before the move passes after it (5 of 5). Code your tests do not reach is not checked."), output);
        Assert.Contains("using AutoMapper.Internal;", _code.Read("App/Orders.cs"));
        Assert.Contains("using AutoMapper.Internal.Mappers;", _code.Read("App/Orders.cs"));
        Assert.Contains("using AutoMapper.EarlierVersions;", _code.Read("App/Orders.cs"));
    }

    [Fact]
    public async Task ABehaviourChangeIsNamedAndExitsWithOne()
    {
        AddSample();
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Wrong);

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("1 test that passed before the move does not pass after it", output);
        Assert.Contains("- `OrderTests.KeepsTheName` in `App.Tests/App.Tests.csproj (net8.0)`: passed, then failed", output);
        Assert.DoesNotContain("`OrderTests.KeepsTheId`", output);
        Assert.DoesNotContain("`OrderTests.AlreadyFails`", output);
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/App.csproj"));
    }

    /// <summary>A test that knows how often it ran. Run 1 is before the move, run 2 after it, and the rest are the second look.</summary>
    private void AddTestThatFails(string when)
    {
        Directory.CreateDirectory(Path.Combine(_code.Root, "obj"));
        _code.Add("App.Tests/CountedTests.cs", $$"""
            using System.IO; using Xunit;
            public class CountedTests
            {
                [Fact] public void Counts()
                {
                    var path = @"{{Path.Combine(_code.Root, "obj", "runs")}}";
                    File.AppendAllText(path, "x");
                    var run = new FileInfo(path).Length;
                    Assert.False({{when}}, "run " + run);
                }
            }
            """);
    }

    [Fact]
    public async Task ATestThatFailsOnceAndThenPassesIsNamedAndNotPutDownToTheMove()
    {
        AddSample();
        AddTestThatFails("run == 2");
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.Contains("(3 of 3), 1 of them only when it was run again.", output);
        Assert.Contains("### Failed after the move, then passed 3 times in a row", output);
        Assert.Contains("- `CountedTests.Counts` in `App.Tests/App.Tests.csproj (net8.0)`: passed, then failed", output);
        Assert.Equal(5, new FileInfo(Path.Combine(_code.Root, "obj", "runs")).Length);
    }

    /// <summary>A move can make a test fail now and then, so passing once is not enough. The files stay moved, lock file included.</summary>
    [Fact]
    public async Task ATestThatFailsAgainAfterTheMoveAndNotWithoutItIsPutDownToTheMove()
    {
        AddSample();
        AddTestThatFails("run is 2 or 4");
        _code.Add("Directory.Build.props", "<Project><PropertyGroup><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile></PropertyGroup></Project>");
        _code.Add("App/packages.lock.json", """{ "version": 1, "dependencies": {} }""");
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("1 test that passed before the move does not pass after it", output);
        Assert.Contains("### Passed before and does not pass now", output);
        Assert.Equal(5, new FileInfo(Path.Combine(_code.Root, "obj", "runs")).Length);
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/App.csproj"));
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/packages.lock.json"));
    }

    [Fact]
    public async Task ATestThatOnlyPassesTheFirstTimeIsNamedAndNotPutDownToTheMove()
    {
        AddSample();
        AddTestThatFails("run > 1");
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.Contains("(2 of 2), except 1 that does not pass a second time without the move either.", output);
        Assert.Contains("### Does not pass a second time without the move either", output);
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/App.csproj"));
    }

    /// <summary>
    /// A test project inside the folder of the project it tests: the second build of the outer one also
    /// compiles what the first build of the inner one left in obj. The move was blamed for that.
    /// </summary>
    [Fact]
    public async Task ProjectsThatOnlyBuildOnceCannotBeComparedAndAreNotTouched()
    {
        AddSample();
        NestTheTests();
        await CommitAsync();
        var before = _code.Read("App/App.csproj");

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.NoBaseline, output);
        Assert.Contains("does not build a second time without the move either", output);
        Assert.Contains("CS0579", output);
        Assert.Equal(before, _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task AnErrorTheMoveBringsIsNotHiddenByAProjectThatOnlyBuildsOnce()
    {
        AddSample();
        NestTheTests();
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", "99.0.0-absent");

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("NU1102", output);
    }

    private void NestTheTests()
    {
        Directory.Move(Path.Combine(_code.Root, "App.Tests"), Path.Combine(_code.Root, "App", "Tests"));
        var project = Path.Combine(_code.Root, "App", "Tests", "App.Tests.csproj");
        File.WriteAllText(project, File.ReadAllText(project).Replace("../App/App.csproj", "../App.csproj"));
        var outer = Path.Combine(_code.Root, "App", "App.csproj");
        File.WriteAllText(outer, File.ReadAllText(outer).Replace("</Project>", "  <ItemGroup><Compile Remove=\"Tests/*.cs\" /></ItemGroup>\n</Project>"));
    }

    [Fact]
    public async Task ABehaviourChangeIsPutBackWhenAskedTo()
    {
        AddSample();
        await CommitAsync();
        var before = _code.Read("App/App.csproj");

        var (exitCode, output) = await RunAsync("--package-version", Feed.Wrong, "--rollback-on-failure");

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("Put back:", output);
        Assert.Contains("None of this is in the files now.", output);
        Assert.Equal(before, _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task APackageThatDoesNotExistIsABuildFailureAndNotASuccess()
    {
        AddSample();
        await CommitAsync();

        // Above every version any folder on the machine may hold, since a restore takes a higher one when it can.
        var (exitCode, output) = await RunAsync("--package-version", "99.0.0-absent");

        Assert.True(exitCode == ExitCodes.BehaviourChanged, output);
        Assert.Contains("does not build or finish after the move", output);
        Assert.Contains("NU1102", output);
    }

    /// <summary>
    /// A restore quietly takes the next version up when the one asked for is missing, and the report
    /// then claimed a result for a package the tests never ran on.
    /// </summary>
    [Fact]
    public async Task TheReportSaysWhenTheTestsRanOnAnotherVersionThanTheOneWritten()
    {
        AddSample();
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--package-version", "0.0.1-earlier");

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.Contains($"0.0.1-earlier was asked for and the restore used {Feed.Working}", output);
    }

    [Fact]
    public async Task CodeThatDoesNotBuildBeforehandIsNotTouched()
    {
        AddSample();
        _code.Add("App/Broken.cs", "this is not C#");
        await CommitAsync();
        var before = _code.Read("App/App.csproj");

        var (exitCode, output) = await RunAsync("--package-version", Feed.Working);

        Assert.True(exitCode == ExitCodes.NoBaseline, output);
        Assert.Contains("None of this is in the files now.", output);
        Assert.Equal(before, _code.Read("App/App.csproj"));
    }

    [Fact]
    public async Task ADirtyTreeIsRefusedAndACleanOneIsNot()
    {
        AddSample();
        await CommitAsync();
        _code.Add("App/Orders2.cs", "// not committed");
        var before = _code.Read("App/App.csproj");

        var dirty = await RunAsync("--no-verify");
        Assert.True(dirty.ExitCode == ExitCodes.DirtyTree, dirty.Output);
        Assert.Contains("App/Orders2.cs", dirty.Output);
        Assert.Equal(before, _code.Read("App/App.csproj"));

        File.Delete(Path.Combine(_code.Root, "App/Orders2.cs"));
        var clean = await RunAsync("--no-verify");
        Assert.True(clean.ExitCode == ExitCodes.Done, clean.Output);
        Assert.Contains(Destinations.DropInPackage, _code.Read("App/App.csproj"));
    }

    /// <summary>
    /// The paid releases themselves, restored from nuget.org into a temporary folder for this test only,
    /// to show that the free ones take the same handler, consumer and assertions.
    /// </summary>
    [Fact]
    public async Task PaidMediatRMassTransitAndFluentAssertionsMoveAndTheTestsStillPass()
    {
        AddSample();
        _code.AddProject("App.Tests/App.Tests.csproj", """
            <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
                <PackageReference Include="xunit" Version="2.9.3" />
                <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
                <PackageReference Include="Microsoft.Extensions.DependencyInjection" Version="9.0.0" />
                <PackageReference Include="MediatR" Version="13.0.0" />
                <PackageReference Include="MassTransit" Version="9.0.0" />
                <PackageReference Include="FluentAssertions" Version="8.0.0" />
            """);
        _code.Add("App.Tests/OrderTests.cs", """
            using System.Threading; using System.Threading.Tasks; using FluentAssertions; using MassTransit; using MassTransit.Testing; using MediatR;
            using Microsoft.Extensions.DependencyInjection; using Xunit;
            namespace App.Tests;
            public record Ask(string Name) : IRequest<string>;
            public class AskHandler : IRequestHandler<Ask, string>
            {
                public Task<string> Handle(Ask request, CancellationToken token) => Task.FromResult("hello " + request.Name);
            }
            public record Sent(string Name);
            public class SentConsumer : IConsumer<Sent> { public Task Consume(ConsumeContext<Sent> context) => Task.CompletedTask; }
            public class OrderTests
            {
                [Fact] public async Task Mediates()
                {
                    var services = new ServiceCollection().AddLogging();
                    services.AddMediatR(cfg =>
                    {
                        cfg.LicenseKey = "";
                        cfg.RegisterServicesFromAssemblyContaining<OrderTests>();
                    });
                    using var provider = services.BuildServiceProvider();
                    (await provider.GetRequiredService<ISender>().Send(new Ask("a"))).Should().Be("hello a");
                }
                [Fact] public async Task Consumes()
                {
                    await using var provider = new ServiceCollection().AddLogging()
                        .AddMassTransitTestHarness(x => x.AddConsumer<SentConsumer>()).BuildServiceProvider(true);
                    var harness = provider.GetRequiredService<ITestHarness>();
                    await harness.Start();
                    await harness.Bus.Publish(new Sent("a"));
                    (await harness.Consumed.Any<Sent>()).Should().BeTrue();
                }
            }
            """);
        await CommitAsync();

        var (exitCode, output) = await RunAsync("--only", "mediatr,masstransit,fluentassertions");

        Assert.True(exitCode == ExitCodes.Done, output);
        Assert.True(output.Contains("Every test that passed before the move passes after it (2 of 2)."), output);
        var project = _code.Read("App.Tests/App.Tests.csproj");
        Assert.Contains("Include=\"MediatR\" Version=\"12.5.0\"", project);
        Assert.Contains("Include=\"MassTransit\" Version=\"8.5.13\"", project);
        Assert.Contains("Include=\"AwesomeAssertions\" Version=\"8.2.0\"", project);
        // Only MediatR 13 brought this one, and the test calls AddLogging.
        Assert.Contains("Include=\"Microsoft.Extensions.Logging\" Version=\"", project);
        Assert.DoesNotContain("LicenseKey", _code.Read("App.Tests/OrderTests.cs"));
    }
}
