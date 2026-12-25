using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Mapsicle.SourceGen.Tests
{
    /// <summary>
    /// The generator package does not pull in a Mapsicle version, so a project can update one and
    /// not the other. What it emits still has to compile there.
    /// </summary>
    public class OlderCoreTests
    {
        private const string Core = @"
namespace Mapsicle
{
    [System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class MapsicleGenerateAttribute : System.Attribute
    {
        public MapsicleGenerateAttribute(System.Type source, System.Type destination) { }
    }

    public static class Mapper
    {
        LIMIT
        public static T? MapTo<T>(this object? source) => default;
        public static void RegisterGenerated<TSource, TDest>(System.Func<TSource, TDest> mapper, bool requiresDepthTracking) { }
    }
}";

        private const string Limit = "public static int MaxObjectsPerCall { get; set; }";

        private const string Hook = @"
namespace Mapsicle
{
    public sealed class GeneratedMapCount
    {
        public static GeneratedMapCount Current { get; } = new();
        public static bool IsFreeRoot(System.Type source) => true;
        public bool Open(bool freeRoot) => true;
        public void Close() { }
        public void Add(int count) { }
        public TDest? MapDerived<TDest>(object source, bool counted) => default;
    }
}";

        private const string WithAList = @"
using System.Collections.Generic;
using Mapsicle;
[assembly: MapsicleGenerate(typeof(OcBox), typeof(OcBoxDto))]
public class OcItem { public int X { get; set; } }
public class OcItemDto { public int X { get; set; } }
public class OcBox { public OcItem? One { get; set; } public List<OcItem> Items { get; set; } = new(); }
public class OcBoxDto { public OcItemDto? One { get; set; } public List<OcItemDto> Items { get; set; } = new(); }";

        private const string Flat = @"
using Mapsicle;
[assembly: MapsicleGenerate(typeof(OcItem), typeof(OcItemDto))]
public class OcItem { public int X { get; set; } }
public class OcItemDto { public int X { get; set; } }";

        [Fact]
        public void ACoreWithTheLimitAndNoHookGetsUncountedMappersAndOneWarning()
        {
            var (output, diagnostics) = Generate(Core.Replace("LIMIT", Limit), WithAList);

            Assert.DoesNotContain("GeneratedMapCount", output);
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal("MSG004", diagnostic.Id);
            Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        }

        [Fact]
        public void ACoreFromBeforeTheLimitGetsUncountedMappersAndNoWarning()
        {
            var (output, diagnostics) = Generate(Core.Replace("LIMIT", ""), WithAList);

            Assert.DoesNotContain("GeneratedMapCount", output);
            Assert.Empty(diagnostics);
        }

        [Fact]
        public void APairThatBuildsOnlyItsRootGetsNoWarning()
        {
            var (_, diagnostics) = Generate(Core.Replace("LIMIT", Limit), Flat);

            Assert.Empty(diagnostics);
        }

        [Fact]
        public void ACoreWithTheHookGetsCountedMappers()
        {
            var (output, diagnostics) = Generate(Core.Replace("LIMIT", Limit) + Hook, WithAList);

            Assert.Contains("count.Open(", output);
            Assert.Contains("count.Add(source.Count)", output);
            Assert.Empty(diagnostics);
        }

        [Fact]
        public void APairThatBuildsOnlyItsRootHoldsNoCall()
        {
            var (output, _) = Generate(Core.Replace("LIMIT", Limit) + Hook, Flat);

            Assert.DoesNotContain("GeneratedMapCount", output);
        }

        /// <summary>The generated source, checked to compile against the given core, and the generator's diagnostics.</summary>
        private static (string Output, Diagnostic[] Diagnostics) Generate(string core, string source)
        {
            var parse = new CSharpParseOptions(LanguageVersion.CSharp9);
            var library = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable);
            var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Where(path => !Path.GetFileName(path).StartsWith("Mapsicle", StringComparison.Ordinal))
                .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
                .ToList();

            var image = new MemoryStream();
            var built = CSharpCompilation
                .Create("Mapsicle", new[] { CSharpSyntaxTree.ParseText(core, parse) }, platform, library)
                .Emit(image);
            Assert.True(built.Success, string.Join("\n", built.Diagnostics));

            platform.Add(MetadataReference.CreateFromImage(image.ToArray()));
            var consumer = CSharpCompilation.Create(
                "OlderCoreProbe", new[] { CSharpSyntaxTree.ParseText(source, parse) }, platform, library);

            var driver = CSharpGeneratorDriver
                .Create(new[] { new MapperGenerator().AsSourceGenerator() }, parseOptions: parse)
                .RunGeneratorsAndUpdateCompilation(consumer, out var updated, out _);

            Assert.Empty(updated.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));

            var result = driver.GetRunResult();
            return (string.Join("\n", result.GeneratedTrees.Select(tree => tree.ToString())), result.Diagnostics.ToArray());
        }
    }
}
