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
    [InlineData("10.1.1", "mapper.ConfigurationProvider.AssertConfigurationIsValid<P>();", true)]
    [InlineData("9.0.0", "configuration.AssertConfigurationIsValid(\"P\");", true)]
    [InlineData("9.0.0", "configuration?.AssertConfigurationIsValid(map);", true)]
    [InlineData("10.1.1", "configuration.AssertConfigurationIsValid();", false)]
    [InlineData("10.1.1", "Assert.Throws<E>(configuration.AssertConfigurationIsValid);", false)]
    [InlineData("11.0.1", "configuration.Internal().AssertConfigurationIsValid<P>();", false)]
    public async Task TheCheckOfOneMapOrProfileGetsItsUsing(string version, string call, bool needed)
    {
        _code.AddProject("App.csproj", Reference(version));
        var source = $"using AutoMapper;\nclass A {{ void M() => {call} }}\n";
        _code.Add("A.cs", source).Add("B.cs", $"class B {{ void M() => {call} }}\n");

        await _code.MoveAsync();

        Assert.Equal(needed ? source.Replace("using AutoMapper;", "using AutoMapper;\nusing AutoMapper.EarlierVersions;") : source, _code.Read("A.cs"));
        Assert.Equal(needed, _code.Read("B.cs").Contains("using AutoMapper.EarlierVersions;"));
        var once = _code.Snapshot();
        await _code.MoveAsync();
        Assert.Equal(once, _code.Snapshot());
    }

    [Theory]
    [InlineData("9.0.0", "mapper.Map(source, target);")]
    [InlineData("10.1.1", "_mapper?.Map<Source, Target>(source, target);")]
    [InlineData("11.0.1", "mapper.Map(source, target, o => o.Items[\"a\"] = 1);")]
    [InlineData("11.0.1", "mapper.Map(source, target, typeof(Source), typeof(Target));")]
    public async Task MappingNullOntoAnObjectIsNotedOnceForCodeFromBefore12(string version, string call)
    {
        _code.AddProject("App/App.csproj", Reference(version)).AddProject("Other/Other.csproj", Reference(version));
        _code.Add("App/A.cs", $"class A {{ void M() {{\n{call}\n{call} }} }}\n").Add("Other/B.cs", $"class B {{ void M() {{ {call} }} }}\n");

        var result = await _code.MoveAsync();

        var note = Assert.Single(result.Findings, f => f.What.Contains("Map(null, existing)"));
        Assert.Equal(("Note", "App/A.cs:2"), (note.Kind, note.Where));
        Assert.EndsWith("compat-differences.md#coming-from-9-to-13", note.What);
        Assert.Equal(ExitCodes.Done, result.ExitCode);
    }

    [Theory]
    [InlineData("12.0.1", "mapper.Map(source, target);")]
    [InlineData("11.0.1", "mapper.Map<Target>(source);")]
    [InlineData("11.0.1", "mapper.Map<Target>(source, options);")]
    [InlineData("11.0.1", "mapper.Map<Source, Target>(source, o => o.Items[\"a\"] = 1);")]
    [InlineData("11.0.1", "mapper.Map(source, typeof(Source), typeof(Target));")]
    [InlineData("11.0.1", "app.Map(\"/health\", Health);")]
    public async Task OtherVersionsAndCallsGetNoNoteAboutMappingNull(string version, string call)
    {
        _code.AddProject("App.csproj", Reference(version));
        _code.Add("A.cs", $"class A {{ void M() {{ {call} }} }}\n");

        Assert.DoesNotContain((await _code.MoveAsync()).Findings, f => f.What.Contains("Map(null, existing)"));
    }

    [Theory]
    [InlineData("11.0.1", "using AutoMapper;\nclass A { object M(PropertyMap map) => map.SourceMember; }\n", true)]
    [InlineData("10.1.1", "using AutoMapper;\nclass A { object? M(PropertyMap? map) => map?.SourceMember.Name; }\n", true)]
    [InlineData("12.0.1", "using AutoMapper;\nclass A { object M(PropertyMap map) => map.SourceMember; }\n", false)]
    [InlineData("11.0.1", "using Other;\nclass A { object M(Link link) => link.SourceMember; }\n", false)]
    [InlineData("11.0.1", "using AutoMapper;\nclass A { [SourceMember(\"B\")] public int C { get; set; } }\n", false)]
    public async Task ReadingTheSourceMemberIsNotedForCodeFromBefore12(string version, string source, bool noted)
    {
        _code.AddProject("App.csproj", Reference(version));
        _code.Add("A.cs", source);

        var result = await _code.MoveAsync();

        var notes = result.Findings.Where(f => f.What.Contains("PropertyMap.SourceMember")).Select(f => (f.Kind, f.Where));
        Assert.Equal(noted ? [("Note", "A.cs:2")] : [], notes);
        Assert.Equal(ExitCodes.Done, result.ExitCode);
    }

    [Theory]
    [InlineData("11.0.1", "using AutoMapper;", "context.Options.Items", true)]
    [InlineData("9.0.0", "using AutoMapper;", "x.Context.Options.Items", true)]
    [InlineData("12.0.1", "using AutoMapper;", "context.Options.Items", false)]
    [InlineData("11.0.1", "using AutoMapper;", "options.Items", false)]
    [InlineData("11.0.1", "using Other;", "context.Options.Items", false)]
    public async Task ReadingItemsThroughTheOptionsOfTheContextIsNotedAtEachPlace(string version, string import, string items, bool noted)
    {
        _code.AddProject("App.csproj", Reference(version));
        _code.Add("A.cs", $"{import}\nclass A {{ void M() {{\nif ({items}.ContainsKey(\"a\")) {{ }}\nvar b = {items}[\"b\"]; }} }}\n");

        var result = await _code.MoveAsync();

        var notes = result.Findings.Where(f => f.What.Contains("TryGetItems")).Select(f => (f.Kind, f.Where));
        Assert.Equal(noted ? [("Note", "A.cs:3"), ("Note", "A.cs:4")] : [], notes);
    }

    [Theory]
    [InlineData("10.1.1", "s => s.On.GetValueOrDefault(true)", true)]
    [InlineData("9.0.0", "s => (object)s.Kid.On.GetValueOrDefault(true).ToString()", true)]
    [InlineData("11.0.1", "s => s.On.GetValueOrDefault(true)", false)]
    [InlineData("10.1.1", "s => s.On.GetValueOrDefault()", false)]
    [InlineData("10.1.1", "s => !s.On.GetValueOrDefault(true)", false)]
    [InlineData("10.1.1", "s => s.On ?? true", false)]
    public async Task ADefaultForNullThatIsLostIsNotedAtEachPlace(string version, string source, bool noted)
    {
        _code.AddProject("App.csproj", Reference(version));
        _code.Add("A.cs", $"class A {{ void M() {{\nx.ForMember(d => d.On, o => o.MapFrom({source}));\ny.MapFrom({source});\nother.Where({source}); }} }}\n");

        var result = await _code.MoveAsync();

        var notes = result.Findings.Where(f => f.What.Contains("GetValueOrDefault")).Select(f => (f.Kind, f.Where));
        Assert.Equal(noted ? [("Note", "A.cs:2"), ("Note", "A.cs:3")] : [], notes);
    }

    [Theory]
    [InlineData("AutoMapper", "10.1.1", "cfg.Advanced.BeforeSeal(p => { });", "BeforeSeal at A.cs:1")]
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", "8.1.1", "cfg.Advanced.BeforeSeal(p => { });", "BeforeSeal at A.cs:1")]
    [InlineData("AutoMapper", "9.0.0", "using AutoMapper.QueryableExtensions; class B : IExpressionBinder { }", "IExpressionBinder at A.cs:1")]
    [InlineData("AutoMapper", "8.0.0", "cfg.CreateMissingTypeMaps = false;", "CreateMissingTypeMaps at A.cs:1")]
    [InlineData("AutoMapper.Extensions.Microsoft.DependencyInjection", "6.1.1", "Mapper.Initialize(c => { });", "Mapper.Initialize at A.cs:1")]
    [InlineData("AutoMapper", "9.0.0", "class M : IObjectMapper { public Expression MapExpression(IConfigurationProvider a, ProfileMap b, IMemberMap c, Expression d, Expression e, Expression f) => d; }", "A.cs:1")]
    [InlineData("AutoMapper", "11.0.1", "class N : INamingConvention { public Regex SplittingExpression { get; } }", "Split method: A.cs:1")]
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
    [InlineData("AutoMapper", "11.0.1", "class N : Splitter { public Regex SplittingExpression { get; } }")]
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

    /// <summary>The highest version in reach is the one compiled against. A lower one below it hid the new shape.</summary>
    [Fact]
    public async Task ACodebaseThatMixesVersionsHasEachProjectRewrittenForItsOwn()
    {
        const string newShape = "var c = new MapperConfiguration(expression, loggerFactory);";
        const string oldShape = "using AutoMapper;\nclass A { TypePair Pair; }";
        _code.AddProject("Old/Old.csproj", Reference("10.1.1")).Add("Old/A.cs", oldShape);
        _code.AddProject("New/New.csproj", Reference("16.0.0") + "<ProjectReference Include=\"../Old/Old.csproj\" />").Add("New/B.cs", newShape)
            .Add("New/OwnTypePair.cs", oldShape);
        _code.AddProject("Tests/Tests.csproj", "<ProjectReference Include=\"../New/New.csproj\" />").Add("Tests/C.cs", newShape);

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Done, result.ExitCode);
        Assert.Contains("using AutoMapper.Internal;", _code.Read("Old/A.cs"));
        Assert.Equal("var c = new MapperConfiguration(expression);", _code.Read("New/B.cs"));
        // On version 16 the plain name cannot be AutoMapper's, so it is somebody else's and stays.
        Assert.Equal(oldShape, _code.Read("New/OwnTypePair.cs"));
        Assert.Equal("var c = new MapperConfiguration(expression);", _code.Read("Tests/C.cs"));
    }

    [Fact]
    public async Task ATestProjectWithoutAReferenceOfItsOwnCanStopTheMove()
    {
        _code.AddProject("App/App.csproj", Reference("10.1.1"));
        _code.AddProject("Tests/Tests.csproj", "<ProjectReference Include=\"../App/App.csproj\" />").Add("Tests/C.cs", "c.Advanced.BeforeSeal(p => { });");

        var result = await _code.MoveAsync();

        Assert.Equal(ExitCodes.Refused, result.ExitCode);
        Assert.Contains(result.Refusals, r => r.Where == "Tests/Tests.csproj" && r.What.Contains("BeforeSeal at Tests/C.cs:1"));
        Assert.Contains(Reference("10.1.1"), _code.Read("App/App.csproj"));
    }

    [Theory]
    [InlineData("new MapperConfiguration(expression, loggerFactory: factory)", "new MapperConfiguration(expression)")]
    [InlineData("new MapperConfiguration(cfg => { cfg.LicenseKey = key; cfg.AddProfile<P>(); }, NullLoggerFactory.Instance)", "new MapperConfiguration(cfg => { cfg.AddProfile<P>(); })")]
    [InlineData("new(expression, factory)", "new(expression)")]
    [InlineData("new MapperConfiguration(loggerFactory: factory, configure: expression)", "new MapperConfiguration(configure: expression)")]
    [InlineData("new Wrapper(expression, factory)", "new Wrapper(expression, factory)")]
    public async Task EveryWayToWriteTheVersion15ConfigurationIsRewritten(string before, string after)
    {
        _code.AddProject("App.csproj", Reference("16.0.0"));
        _code.Add("A.cs", $"MapperConfiguration c = {before};");

        await _code.MoveAsync();

        Assert.Equal($"MapperConfiguration c = {after};", _code.Read("A.cs"));
    }
}
