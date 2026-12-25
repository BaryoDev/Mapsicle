using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mapsicle;
using Xunit;

[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimOuter), typeof(Mapsicle.SourceGen.Tests.LimOuterDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimBox), typeof(Mapsicle.SourceGen.Tests.LimBoxDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimScalars), typeof(Mapsicle.SourceGen.Tests.LimScalarsDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimCaller), typeof(Mapsicle.SourceGen.Tests.LimCallerDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimFixed), typeof(Mapsicle.SourceGen.Tests.LimFixedDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimFan0), typeof(Mapsicle.SourceGen.Tests.LimFan0Dto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimSixteen), typeof(Mapsicle.SourceGen.Tests.LimSixteenDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LimSeventeen), typeof(Mapsicle.SourceGen.Tests.LimSeventeenDto))]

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

    public enum LimFrom { None, One, Two }
    public enum LimTo { None, One, Two }

    /// <summary>Lists the generated loop fills with no object for any element.</summary>
    public class LimScalars
    {
        public List<LimFrom> Kinds { get; set; } = new();
        public int[] Numbers { get; set; } = Array.Empty<int>();
        public string[] Words { get; set; } = Array.Empty<string>();
    }

    public class LimScalarsDto
    {
        public List<LimTo> Kinds { get; set; } = new();
        public List<int> Numbers { get; set; } = new();
        public List<string> Words { get; set; } = new();
    }

    /// <summary>Its getter maps with the generated extension, inside the call that reads it.</summary>
    public class LimCaller
    {
        public List<LimLeaf> Leaves { get; set; } = new();
        internal LimBox[] Hidden = Array.Empty<LimBox>();
        public int Mapped => Hidden.Count(box => box.MapTo<LimBoxDto>() is not null);
    }

    public class LimCallerDto { public List<LimLeafDto> Leaves { get; set; } = new(); public int Mapped { get; set; } }

    /// <summary>No collection, and twice as many objects at each step down.</summary>
    public class LimFan0 { public LimFan1? A { get; set; } public LimFan1? B { get; set; } }
    public class LimFan0Dto { public LimFan1Dto? A { get; set; } public LimFan1Dto? B { get; set; } }
    public class LimFan1 { public LimFan2? A { get; set; } public LimFan2? B { get; set; } }
    public class LimFan1Dto { public LimFan2Dto? A { get; set; } public LimFan2Dto? B { get; set; } }
    public class LimFan2 { public LimFan3? A { get; set; } public LimFan3? B { get; set; } }
    public class LimFan2Dto { public LimFan3Dto? A { get; set; } public LimFan3Dto? B { get; set; } }
    public class LimFan3 { public LimFan4? A { get; set; } public LimFan4? B { get; set; } }
    public class LimFan3Dto { public LimFan4Dto? A { get; set; } public LimFan4Dto? B { get; set; } }
    public class LimFan4 { public int X { get; set; } }
    public class LimFan4Dto { public int X { get; set; } }

    /// <summary>Sixteen objects inside its own, the most an extension leaves uncounted: five of three and a leaf.</summary>
    public class LimSixteen { public LimFan3? A { get; set; } public LimFan3? B { get; set; } public LimFan3? C { get; set; } public LimFan3? D { get; set; } public LimFan3? E { get; set; } public LimLeaf? F { get; set; } }
    public class LimSixteenDto { public LimFan3Dto? A { get; set; } public LimFan3Dto? B { get; set; } public LimFan3Dto? C { get; set; } public LimFan3Dto? D { get; set; } public LimFan3Dto? E { get; set; } public LimLeafDto? F { get; set; } }

    public class LimSeventeen { public LimSixteenPart? P { get; set; } public LimLeaf? F { get; set; } public LimLeaf? G { get; set; } }
    public class LimSeventeenDto { public LimSixteenPartDto? P { get; set; } public LimLeafDto? F { get; set; } public LimLeafDto? G { get; set; } }
    public class LimSixteenPart { public LimFan2? A { get; set; } public LimFan2? B { get; set; } }
    public class LimSixteenPartDto { public LimFan2Dto? A { get; set; } public LimFan2Dto? B { get; set; } }

    /// <summary>Maps pairs of two objects from a getter, by the generated extension or by the runtime door.</summary>
    public class LimFewCaller
    {
        internal LimFixed[] Hidden = Array.Empty<LimFixed>();
        internal bool ByObject;
        public int Mapped => Hidden.Count(few => (ByObject ? ((object)few).MapTo<LimFixedDto>() : few.MapTo<LimFixedDto>()) is not null);
    }

    public class LimFewCallerDto { public int Mapped { get; set; } }

    /// <summary>The same getter in a pair that can only build two objects.</summary>
    public class LimFixed
    {
        public LimLeaf? Leaf { get; set; }
        internal LimBox[] Hidden = Array.Empty<LimBox>();
        public int Mapped => Hidden.Count(box => box.MapTo<LimBoxDto>() is not null);
    }

    public class LimFixedDto { public LimLeafDto? Leaf { get; set; } public int Mapped { get; set; } }

    /// <summary>
    /// A generated map counts toward <see cref="Mapper.MaxObjectsPerCall"/> what the runtime mapper
    /// counts for the same graph: one for each object built, and one for each list element with no
    /// object built for it.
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
        public void ThreeListsOf100InADeclaredPairReachALimitOf1000(string door)
        {
            var source = new LimOuter { Items = Lists(100) };

            AtLimit(1_000, () => Trips(() => door switch
            {
                "extension" => source.MapTo<LimOuterDto>(),
                "object" => ((object)source).MapTo<LimOuterDto>(),
                _ => Mapper.MapTo<LimOuter, LimOuterDto>(source),
            }));
        }

        [Fact]
        public void TheSameListsWithNoPairDeclaredReachTheLimit()
        {
            object source = new LimUndeclared { Items = Lists(100) };

            AtLimit(1_000, () => Trips(() => source.MapTo<LimUndeclaredDto>()));
        }

        [Fact]
        public void ADeclaredPairUnderAnUndeclaredRootIsCountedInside()
        {
            object source = new LimHolder { Outer = new LimOuter { Items = Lists(20) } };

            // The holder, the outer, 20 middles, 400 inners and 8,000 leaves.
            AtLimit(8_422, () => Assert.Equal(8_000, Leaves(source.MapTo<LimHolderDto>()!.Outer)));
            AtLimit(8_421, () => Trips(() => source.MapTo<LimHolderDto>()));
        }

        [Fact]
        public void AListDoorCountsWhatEachDeclaredItemBuilds()
        {
            static List<LimBox> Boxes(int count) =>
                Enumerable.Range(0, count).Select(_ => new LimBox { Kids = { new LimLeaf(), new LimLeaf() } }).ToList();

            AtLimit(30, () =>
            {
                Assert.Equal(10, Boxes(10).MapTo<LimBox, LimBoxDto>().Count);
                Trips(() => Boxes(11).MapTo<LimBox, LimBoxDto>());
            });
        }

        [Fact]
        public void TheCountStartsAgainAfterEachExtensionCall()
        {
            var box = new LimBox { Kids = { new LimLeaf(), new LimLeaf() } };

            AtLimit(3, () =>
            {
                for (var i = 0; i < 3; i++) Assert.Equal(2, box.MapTo<LimBoxDto>()!.Kids.Count);

                box.Kids.Add(new LimLeaf());
                Trips(() => box.MapTo<LimBoxDto>());

                box.Kids.RemoveAt(2);
                Assert.Equal(2, box.MapTo<LimBoxDto>()!.Kids.Count);
            });
        }

        [Fact]
        public void AnExtensionCalledFromAGetterSharesTheOuterCount()
        {
            var source = new LimCaller { Leaves = { new LimLeaf() }, Hidden = new LimBox[8] };
            for (var i = 0; i < 8; i++) source.Hidden[i] = new LimBox();

            // The caller, its leaf and the eight the getter maps.
            AtLimit(10, () => Assert.Equal(8, source.MapTo<LimCallerDto>()!.Mapped));
            AtLimit(9, () => Trips(() => source.MapTo<LimCallerDto>()));
        }

        [Fact]
        public void AnExtensionThatCanOnlyBuildAFewObjectsCountsNothingAndSharesNoCount()
        {
            var source = new LimFixed { Leaf = new LimLeaf(), Hidden = new LimBox[8] };
            for (var i = 0; i < 8; i++) source.Hidden[i] = new LimBox { Kids = { new LimLeaf(), new LimLeaf() } };

            // Each box is a call of its own: itself and its two kids.
            AtLimit(3, () => Assert.Equal(8, source.MapTo<LimFixedDto>()!.Mapped));
            AtLimit(2, () => Trips(() => source.MapTo<LimFixedDto>()));

            // The runtime door holds one call for the source, its leaf and all eight boxes.
            AtLimit(26, () => Assert.Equal(8, ((object)source).MapTo<LimFixedDto>()!.Mapped));
            AtLimit(25, () => Trips(() => ((object)source).MapTo<LimFixedDto>()));
        }

        [Fact]
        public void APairWithNoCollectionStillReachesTheLimitWhenItsTypesFanOut()
        {
            var source = Fan();

            // The root, then 2, 4, 8 and 16.
            AtLimit(31, () => Assert.NotNull(source.MapTo<LimFan0Dto>()!.B!.B!.B!.B));
            AtLimit(30, () => Trips(() => source.MapTo<LimFan0Dto>()));
        }

        [Fact]
        public void AnExtensionCountsFromSeventeenObjectsInsideItsOwn()
        {
            var three = new LimFan3 { A = new LimFan4(), B = new LimFan4() };
            var two = new LimFan2 { A = three, B = three };
            var sixteen = new LimSixteen { A = three, B = three, C = three, D = three, E = three, F = new LimLeaf() };
            var seventeen = new LimSeventeen { P = new LimSixteenPart { A = two, B = two }, F = new LimLeaf(), G = new LimLeaf() };

            AtLimit(1, () => Assert.NotNull(sixteen.MapTo<LimSixteenDto>()!.E!.B));

            // The seventeen and the root.
            AtLimit(18, () => Assert.NotNull(seventeen.MapTo<LimSeventeenDto>()!.P!.B!.B!.B));
            AtLimit(17, () => Trips(() => seventeen.MapTo<LimSeventeenDto>()));
        }

        [Fact]
        public void AnExtensionThatCountsNothingCountsNothingInsideAnotherCallEither()
        {
            var source = new LimFewCaller { Hidden = new LimFixed[8] };
            for (var i = 0; i < 8; i++) source.Hidden[i] = new LimFixed { Leaf = new LimLeaf() };

            AtLimit(1, () => Assert.Equal(8, ((object)source).MapTo<LimFewCallerDto>()!.Mapped));

            // The runtime door counts the eight and their leaves.
            source.ByObject = true;
            AtLimit(16, () => Assert.Equal(8, ((object)source).MapTo<LimFewCallerDto>()!.Mapped));
            AtLimit(15, () => Trips(() => ((object)source).MapTo<LimFewCallerDto>()));
        }

        private static LimFan0 Fan()
        {
            var four = new LimFan4();
            var three = new LimFan3 { A = four, B = four };
            var two = new LimFan2 { A = three, B = three };
            var one = new LimFan1 { A = two, B = two };
            return new LimFan0 { A = one, B = one };
        }

        [Fact]
        public void GeneratedCodeCalledWithNoMapperCallOpenLeavesNoCountBehind()
        {
            var box = new LimBox { Kids = { new LimLeaf(), new LimLeaf(), new LimLeaf() } };

            AtLimit(4, () =>
            {
                for (var i = 0; i < 5; i++) GeneratedMapCount.Current.Add(1);
                Assert.Equal(3, box.MapTo<LimBoxDto>()!.Kids.Count);
            });
        }

        public static IEnumerable<object[]> Graphs()
        {
            var pet = new ConfPet { Name = "a" };
            var collie = new ConfCollie { Name = "b", Breed = "c" };
            var item = new ConfItem { Sku = "s" };
            var deep = new ConfInner2 { City = "x", Deep = new ConfDeep() };

            yield return Graph("flat", new ConfFlat());
            yield return Graph("nested", new ConfNest { Inner = deep }, extension: 1);
            yield return Graph("nested, null child", new ConfNest { Inner = new ConfInner2() }, extension: 1);
            yield return Graph("nested, null", new ConfNest(), extension: 1);
            yield return Graph("list", new ConfList { Items = { item, item, item }, Numbers = new[] { 1, 2, 3, 4 } });
            yield return Graph("list, null items, then an empty one", new ConfList { Items = { item, null!, null! } }, emptyLast: true);
            yield return Graph("list, then an empty one", new ConfList { Items = { item, item, item } }, emptyLast: true);
            yield return Graph("lists, both empty", new ConfList(), emptyLast: true);
            yield return Graph("empty list, then numbers", new ConfList { Numbers = new[] { 1 } });
            yield return Graph("list, null", new ConfList { Items = null!, Numbers = null! });
            yield return Graph("scalars", new LimScalars
            {
                Kinds = { LimFrom.One, LimFrom.Two },
                Numbers = new[] { 1, 2, 3 },
                Words = new[] { "a", null!, "c", "d" },
            });
            yield return Graph("every list face", new ConfSeq
            {
                A = { item },
                B = { item, item },
                C = { item, null! },
                D = { item },
                E = { item, item },
                F = new[] { item, null! },
            });
            yield return Graph("member of the exact type", new ConfOwner { Pet = pet }, extension: 1);
            yield return Graph("member of a derived type", new ConfOwner { Pet = collie }, extension: 1);
            yield return Graph("items of a derived type", new ConfKennel { Pets = { pet, collie, null!, collie }, Boarders = new[] { collie, pet } });
            yield return Graph("covariant list", new ConfCovariant { Pets = { new ConfDog(), new ConfDog() } });
            yield return Graph("array of the same type", new ConfTagged { Tags = new[] { new ConfTag(), new ConfTag() } });
            yield return Graph("flattened", new ConfFlatten { Inner = deep }, extension: 1);
            yield return Graph("fan out", Fan());
            yield return Graph("three lists", new LimOuter { Items = Lists(4) });

            var loop = new ConfLoopBack { Name = "l" };
            loop.Owner = new ConfLoopOwner { Pet = loop };
            yield return Graph("cycle through a derived type", loop.Owner, extension: 2);

            static object[] Graph(string name, object source, bool emptyLast = false, int? extension = null) =>
                new[] { name, source, emptyLast, extension! };
        }

        /// <remarks>
        /// Two differences are expected. The runtime map asks the limit as it enters a collection,
        /// so one that ends on an empty collection needs room for one more. The extension of a pair
        /// that can only build a few objects counts nothing, so it fits in the lowest limit there
        /// is, or in what the runtime map of its derived member costs alone.
        /// </remarks>
        [Theory]
        [MemberData(nameof(Graphs))]
        public void AGeneratedMapCostsWhatTheRuntimeMapCosts(string name, object source, bool emptyLast, int? extension)
        {
            var (viaObject, viaExtension) = source switch
            {
                ConfFlat s => (Costs(() => source.MapTo<ConfFlatDto>()), Costs(() => s.MapTo<ConfFlatDto>())),
                ConfNest s => (Costs(() => source.MapTo<ConfNestDto>()), Costs(() => s.MapTo<ConfNestDto>())),
                ConfList s => (Costs(() => source.MapTo<ConfListDto>()), Costs(() => s.MapTo<ConfListDto>())),
                LimScalars s => (Costs(() => source.MapTo<LimScalarsDto>()), Costs(() => s.MapTo<LimScalarsDto>())),
                ConfSeq s => (Costs(() => source.MapTo<ConfSeqDto>()), Costs(() => s.MapTo<ConfSeqDto>())),
                ConfOwner s => (Costs(() => source.MapTo<ConfOwnerDto>()), Costs(() => s.MapTo<ConfOwnerDto>())),
                ConfKennel s => (Costs(() => source.MapTo<ConfKennelDto>()), Costs(() => s.MapTo<ConfKennelDto>())),
                ConfCovariant s => (Costs(() => source.MapTo<ConfCovariantDto>()), Costs(() => s.MapTo<ConfCovariantDto>())),
                ConfTagged s => (Costs(() => source.MapTo<ConfTaggedDto>()), Costs(() => s.MapTo<ConfTaggedDto>())),
                ConfFlatten s => (Costs(() => source.MapTo<ConfFlattenDto>()), Costs(() => s.MapTo<ConfFlattenDto>())),
                LimFan0 s => (Costs(() => source.MapTo<LimFan0Dto>()), Costs(() => s.MapTo<LimFan0Dto>())),
                LimOuter s => (Costs(() => source.MapTo<LimOuterDto>()), Costs(() => s.MapTo<LimOuterDto>())),
                ConfLoopOwner s => (Costs(() => source.MapTo<ConfLoopOwnerDto>()), Costs(() => s.MapTo<ConfLoopOwnerDto>())),
                _ => throw new InvalidOperationException(name),
            };

            int runtime;
            typeof(Mapper).GetMethod("ResetGeneratedRegistrations", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);
            try
            {
                runtime = source switch
                {
                    ConfFlat => Costs(() => source.MapTo<ConfFlatDto>()),
                    ConfNest => Costs(() => source.MapTo<ConfNestDto>()),
                    ConfList => Costs(() => source.MapTo<ConfListDto>()),
                    LimScalars => Costs(() => source.MapTo<LimScalarsDto>()),
                    ConfSeq => Costs(() => source.MapTo<ConfSeqDto>()),
                    ConfOwner => Costs(() => source.MapTo<ConfOwnerDto>()),
                    ConfKennel => Costs(() => source.MapTo<ConfKennelDto>()),
                    ConfCovariant => Costs(() => source.MapTo<ConfCovariantDto>()),
                    ConfTagged => Costs(() => source.MapTo<ConfTaggedDto>()),
                    ConfFlatten => Costs(() => source.MapTo<ConfFlattenDto>()),
                    LimFan0 => Costs(() => source.MapTo<LimFan0Dto>()),
                    LimOuter => Costs(() => source.MapTo<LimOuterDto>()),
                    _ => Costs(() => source.MapTo<ConfLoopOwnerDto>()),
                };
            }
            finally
            {
                global::Mapsicle.Generated.MapsicleGeneratedMappers.Register();
            }

            var expected = emptyLast ? runtime - 1 : runtime;
            Assert.Equal((expected, extension ?? expected), (viaObject, viaExtension));
        }

        [Fact]
        public void ACycleBackToTheRootBuildsTheRootOnceMoreThroughTheExtension()
        {
            var owner = new ConfLoopOwner();
            owner.Pet = new ConfLoopBack { Owner = owner };

            Assert.Null(((object)owner).MapTo<ConfLoopOwnerDto>()!.Pet!.Owner);
            Assert.Null(owner.MapTo<ConfLoopOwnerDto>()!.Pet!.Owner!.Pet);
        }

        /// <summary>The lowest limit the map fits in.</summary>
        private static int Costs(Func<object?> map)
        {
            for (var limit = 1; limit <= 500; limit++)
            {
                var fits = true;
                AtLimit(limit, () =>
                {
                    try
                    {
                        Assert.NotNull(map());
                    }
                    catch (InvalidOperationException hit) when (hit.Message.Contains("MaxObjectsPerCall"))
                    {
                        fits = false;
                    }
                });
                if (fits) return limit;
            }

            throw new InvalidOperationException("The map costs more than 500.");
        }
    }
}
