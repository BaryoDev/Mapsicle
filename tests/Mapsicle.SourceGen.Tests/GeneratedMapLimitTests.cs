using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle;
using Xunit;

[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimOuter), typeof(Mapsicle.SourceGen.Tests.LimOuterDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimBox), typeof(Mapsicle.SourceGen.Tests.LimBoxDto))]

namespace Mapsicle.SourceGen.Tests
{
    public class LimLeaf { public int X { get; set; } }
    public class LimLeafDto { public int X { get; set; } }

    public class LimInner { public List<LimLeaf> Items { get; set; } = new(); }
    public class LimInnerDto { public List<LimLeafDto> Items { get; set; } = new(); }

    public class LimMiddle { public List<LimInner> Items { get; set; } = new(); }
    public class LimMiddleDto { public List<LimInnerDto> Items { get; set; } = new(); }

    /// <summary>Three nested lists, declared for the generator.</summary>
    public class LimOuter { public List<LimMiddle> Items { get; set; } = new(); }
    public class LimOuterDto { public List<LimMiddleDto> Items { get; set; } = new(); }

    /// <summary>The same three lists, with no pair declared anywhere in the graph.</summary>
    public class LimUndeclared { public List<LimMiddle> Items { get; set; } = new(); }
    public class LimUndeclaredDto { public List<LimMiddleDto> Items { get; set; } = new(); }

    /// <summary>Not declared itself, but it holds a declared pair.</summary>
    public class LimHolder { public LimOuter? Outer { get; set; } }
    public class LimHolderDto { public LimOuterDto? Outer { get; set; } }

    public class LimBox { public List<LimLeaf> Kids { get; set; } = new(); }
    public class LimDerivedBox : LimBox { }
    public class LimBoxDto { public List<LimLeafDto> Kids { get; set; } = new(); }

    /// <summary>
    /// The README and the changelog say what <see cref="Mapper.MaxObjectsPerCall"/> does not count
    /// in a source-generated map. These hold that text to what the code does: when generated code
    /// starts to count, they fail and the text has to change with them.
    /// </summary>
    [Collection("SourceGenRegistry")]
    public class GeneratedMapLimitTests
    {
        private static List<LimMiddle> Lists(int each)
        {
            var leaf = new LimLeaf { X = 1 };
            var inner = new LimInner { Items = Enumerable.Repeat(leaf, each).ToList() };
            var middle = new LimMiddle { Items = Enumerable.Repeat(inner, each).ToList() };
            return Enumerable.Repeat(middle, each).ToList();
        }

        private static int Leaves(LimOuterDto? dto) => dto!.Items.Sum(m => m.Items.Sum(i => i.Items.Count));

        private static void AtLimit(int limit, Action body)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = limit;
            try
            {
                body();
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        private static void Trips(Func<object?> map) =>
            Assert.Contains("MaxObjectsPerCall", Assert.ThrowsAny<InvalidOperationException>(() => map()).Message);

        [Theory]
        [InlineData("extension")]
        [InlineData("object")]
        [InlineData("typed")]
        public void ThreeListsOf100InADeclaredPairBuildAMillionLeavesAtALimitOf1000(string door)
        {
            var source = new LimOuter { Items = Lists(100) };

            AtLimit(1_000, () => Assert.Equal(1_000_000, Leaves(door switch
            {
                "extension" => source.MapTo<LimOuterDto>(),
                "object" => ((object)source).MapTo<LimOuterDto>(),
                _ => Mapper.MapTo<LimOuter, LimOuterDto>(source),
            })));
        }

        [Fact]
        public void TheSameListsWithNoPairDeclaredReachTheLimit()
        {
            object source = new LimUndeclared { Items = Lists(100) };

            AtLimit(1_000, () => Trips(() => source.MapTo<LimUndeclaredDto>()));
        }

        [Fact]
        public void ADeclaredPairUnderAnUndeclaredRootIsNotCountedInsideEither()
        {
            object source = new LimHolder { Outer = new LimOuter { Items = Lists(20) } };

            AtLimit(1_000, () => Assert.Equal(8_000, Leaves(source.MapTo<LimHolderDto>()!.Outer)));
        }

        [Fact]
        public void TheExtensionCostsNothingForTheExactTypeAndIsCountedForADerivedOne()
        {
            var kids = new List<LimLeaf> { new(), new(), new() };
            LimBox exact = new LimBox { Kids = kids };
            LimBox derived = new LimDerivedBox { Kids = kids };

            AtLimit(1, () =>
            {
                Assert.Equal(3, exact.MapTo<LimBoxDto>()!.Kids.Count);
                Trips(() => derived.MapTo<LimBoxDto>());
            });
        }

        [Fact]
        public void AListDoorCountsOneForEachDeclaredItem()
        {
            static List<LimBox> Boxes(int count) =>
                Enumerable.Range(0, count).Select(_ => new LimBox { Kids = { new LimLeaf(), new LimLeaf() } }).ToList();

            AtLimit(10, () =>
            {
                Assert.Equal(10, Boxes(10).MapTo<LimBox, LimBoxDto>().Count);
                Trips(() => Boxes(11).MapTo<LimBox, LimBoxDto>());
            });
        }
    }
}
