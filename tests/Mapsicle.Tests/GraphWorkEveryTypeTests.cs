using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;
using static Mapsicle.Tests.GraphWorkBoundTests;

namespace Mapsicle.Tests
{
    /// <summary>
    /// The limit counts every object a call builds, not only those of types that can reach their
    /// own type. Types that never repeat can still multiply, and plain items can ride on a graph
    /// that does.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class GraphWorkEveryTypeTests
    {
        // Twelve distinct types, each with two members leading to one object of the next:
        // 4,096 paths to the leaf and no type that reaches itself.
        public class Ev0 { public Ev1? A { get; set; } public Ev1? B { get; set; } }
        public class Ev1 { public Ev2? A { get; set; } public Ev2? B { get; set; } }
        public class Ev2 { public Ev3? A { get; set; } public Ev3? B { get; set; } }
        public class Ev3 { public Ev4? A { get; set; } public Ev4? B { get; set; } }
        public class Ev4 { public Ev5? A { get; set; } public Ev5? B { get; set; } }
        public class Ev5 { public Ev6? A { get; set; } public Ev6? B { get; set; } }
        public class Ev6 { public Ev7? A { get; set; } public Ev7? B { get; set; } }
        public class Ev7 { public Ev8? A { get; set; } public Ev8? B { get; set; } }
        public class Ev8 { public Ev9? A { get; set; } public Ev9? B { get; set; } }
        public class Ev9 { public Ev10? A { get; set; } public Ev10? B { get; set; } }
        public class Ev10 { public Ev11? A { get; set; } public Ev11? B { get; set; } }
        public class Ev11 { public EvLeaf? A { get; set; } public EvLeaf? B { get; set; } }
        public class EvLeaf { public string Name { get; set; } = ""; public EvItem? Item { get; set; } }
        public class EvItem { public int X { get; set; } }

        public class EvDto0 { public EvDto1? A { get; set; } public EvDto1? B { get; set; } }
        public class EvDto1 { public EvDto2? A { get; set; } public EvDto2? B { get; set; } }
        public class EvDto2 { public EvDto3? A { get; set; } public EvDto3? B { get; set; } }
        public class EvDto3 { public EvDto4? A { get; set; } public EvDto4? B { get; set; } }
        public class EvDto4 { public EvDto5? A { get; set; } public EvDto5? B { get; set; } }
        public class EvDto5 { public EvDto6? A { get; set; } public EvDto6? B { get; set; } }
        public class EvDto6 { public EvDto7? A { get; set; } public EvDto7? B { get; set; } }
        public class EvDto7 { public EvDto8? A { get; set; } public EvDto8? B { get; set; } }
        public class EvDto8 { public EvDto9? A { get; set; } public EvDto9? B { get; set; } }
        public class EvDto9 { public EvDto10? A { get; set; } public EvDto10? B { get; set; } }
        public class EvDto10 { public EvDto11? A { get; set; } public EvDto11? B { get; set; } }
        public class EvDto11 { public EvLeafDto? A { get; set; } public EvLeafDto? B { get; set; } }

        public class EvLeafDto
        {
            public static int Built;
            public EvLeafDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public EvItemDto? Item { get; set; }
        }

        public class EvItemDto
        {
            public static int Built;
            public EvItemDto() { Interlocked.Increment(ref Built); }
            public int X { get; set; }
        }

        /// <summary>A node that links the others and carries plain items of its own.</summary>
        public class EvNode
        {
            public string Name { get; set; } = "";
            public List<EvItem> Items { get; set; } = new();
            public Dictionary<int, EvItem> ByKey { get; set; } = new();
            public List<EvNode> Links { get; set; } = new();
        }

        public class EvNodeDto
        {
            public string Name { get; set; } = "";
            public List<EvItemDto> Items { get; set; } = new();
            public Dictionary<int, EvItemDto> ByKey { get; set; } = new();
            public List<EvNodeDto> Links { get; set; } = new();
        }

        public enum EvDoor { CoreUntyped, CoreTyped, CoreList, CoreTypedList, FactoryUntyped, FactoryList }

        public static IEnumerable<object[]> EvDoors() =>
            Enum.GetValues(typeof(EvDoor)).Cast<EvDoor>().Select(door => new object[] { door });

        internal static Ev0 DistinctLadder()
        {
            var leaf = new EvLeaf { Name = "leaf", Item = new EvItem { X = 1 } };
            var e11 = new Ev11 { A = leaf, B = leaf };
            var e10 = new Ev10 { A = e11, B = e11 };
            var e9 = new Ev9 { A = e10, B = e10 };
            var e8 = new Ev8 { A = e9, B = e9 };
            var e7 = new Ev7 { A = e8, B = e8 };
            var e6 = new Ev6 { A = e7, B = e7 };
            var e5 = new Ev5 { A = e6, B = e6 };
            var e4 = new Ev4 { A = e5, B = e5 };
            var e3 = new Ev3 { A = e4, B = e4 };
            var e2 = new Ev2 { A = e3, B = e3 };
            var e1 = new Ev1 { A = e2, B = e2 };
            return new Ev0 { A = e1, B = e1 };
        }

        /// <summary>Five nodes that each link the others, each carrying <paramref name="items"/> plain items.</summary>
        internal static EvNode Loaded(int items, bool keyed)
        {
            var nodes = Enumerable.Range(0, 5).Select(i => new EvNode { Name = "n" + i }).ToArray();
            foreach (var node in nodes)
            {
                for (var i = 0; i < items; i++)
                {
                    if (keyed) node.ByKey[i] = new EvItem { X = i };
                    else node.Items.Add(new EvItem { X = i });
                }

                foreach (var to in nodes)
                {
                    if (to != node) node.Links.Add(to);
                }
            }

            return nodes[0];
        }

        private static object? Through<TSource, TDest>(EvDoor door, TSource root, int limit)
            where TSource : class
        {
            var factory = Factory(limit);
            return WithLimit<object?>(limit, () => door switch
            {
                EvDoor.CoreUntyped => Mapper.MapTo<TDest>(root),
                EvDoor.CoreTyped => root.MapTo<TSource, TDest>(),
                EvDoor.CoreList => ((IEnumerable)new List<TSource> { root }).MapTo<TDest>(),
                EvDoor.CoreTypedList => new List<TSource> { root }.MapTo<TSource, TDest>(),
                EvDoor.FactoryUntyped => factory.MapTo<TDest>(root),
                EvDoor.FactoryList => factory.MapTo<TDest>((IEnumerable)new List<TSource> { root }),
                _ => throw new ArgumentOutOfRangeException(nameof(door)),
            });
        }

        [Theory]
        [MemberData(nameof(EvDoors))]
        public void ALadderOfDistinctTypesIsCounted(EvDoor door)
        {
            // 4,096 leaves under the default. A ladder of thirty such types never finished.
            EvLeafDto.Built = 0;
            var dto = (EvDto0?)Unwrap(Through<Ev0, EvDto0>(door, DistinctLadder(), 100_000));
            Assert.Equal(4_096, EvLeafDto.Built);
            Assert.NotNull(dto!.B!.B!.B!.B!.B!.B!.B!.B!.B!.B!.B!.B!.Item);

            EvLeafDto.Built = 0;
            Stopped(() => Through<Ev0, EvDto0>(door, DistinctLadder(), 1_000));
            Assert.True(EvLeafDto.Built < 1_000, $"{EvLeafDto.Built} leaves");
        }

        [Theory]
        [MemberData(nameof(EvDoors))]
        public void PlainItemsInAGraphAreCounted(EvDoor door)
        {
            // 65 copies of the nodes, each holding 100 items: 6,500 items, 65 nodes, and 196 links
            // refused as repeats (four links each, less the 64 that built a copy). 6,761 units.
            EvItemDto.Built = 0;
            var dto = (EvNodeDto?)Unwrap(Through<EvNode, EvNodeDto>(door, Loaded(100, keyed: false), 6_761));
            Assert.Equal(6_500, EvItemDto.Built);
            Assert.Equal(100, dto!.Links[0].Links[1].Items.Count);

            EvItemDto.Built = 0;
            Stopped(() => Through<EvNode, EvNodeDto>(door, Loaded(100, keyed: false), 6_000));
            Assert.True(EvItemDto.Built <= 6_000, $"{EvItemDto.Built} items");
        }

        [Theory]
        [MemberData(nameof(EvDoors))]
        public void PlainEntriesInAGraphAreCounted(EvDoor door)
        {
            // Each entry costs the object built for it, as an item does.
            EvItemDto.Built = 0;
            Unwrap(Through<EvNode, EvNodeDto>(door, Loaded(100, keyed: true), 6_761));
            Assert.Equal(6_500, EvItemDto.Built);

            Stopped(() => Through<EvNode, EvNodeDto>(door, Loaded(100, keyed: true), 6_000));
        }

        [Fact]
        public void AListOfPlainObjectsTheCallerHandsInIsCounted()
        {
            // Each item costs the object built for it and nothing more: 5,000 items cost 5,000.
            var items = Enumerable.Range(0, 5_000).Select(i => new EvItem { X = i }).ToList();

            Assert.Equal(5_000, WithLimit(5_000, () => ((IEnumerable)items).MapTo<EvItemDto>()).Count);
            Assert.Equal(5_000, WithLimit(5_000, () => items.MapTo<EvItem, EvItemDto>()).Count);
            Assert.Equal(5_000, Factory(5_000).MapTo<EvItemDto>((IEnumerable)items).Count);

            Stopped(() => WithLimit(4_999, () => ((IEnumerable)items).MapTo<EvItemDto>()));
            Stopped(() => WithLimit(4_999, () => items.MapTo<EvItem, EvItemDto>()));
            Stopped(() => Factory(4_999).MapTo<EvItemDto>((IEnumerable)items));
        }

        /// <summary>Runs user code during a map and swallows what it throws, as a getter can.</summary>
        public class EvSwallow
        {
            [IgnoreMap] public Action? Run { get; set; }

            public string? Fire
            {
                get
                {
                    try
                    {
                        Run?.Invoke();
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    return "f";
                }
            }
        }

        public class EvSwallowDto { public string? Fire { get; set; } }

        [Fact]
        public void AStaticCallStoppedInsideAFactoryCallStopsTheFactoryCall()
        {
            var source = new EvSwallow { Run = () => Mapper.MapTo<GwNodeDto>(Complete(9)) };

            Stopped(() => WithLimit(1_000, () => Factory(null).MapTo<EvSwallowDto>(source)));
            Stopped(() => WithLimit(1_000, () => Factory(null).MapTo<EvSwallowDto>((IEnumerable)new List<EvSwallow> { source })));

            // Nothing is left behind for the next call on the thread.
            Assert.Equal("f", Factory(null).MapTo<EvSwallowDto>(new EvSwallow())!.Fire);
            Assert.Equal("f", Mapper.MapTo<EvSwallowDto>(new EvSwallow())!.Fire);
        }

        [Fact]
        public void AFactoryCallStoppedInsideAStaticCallStopsTheStaticCall()
        {
            var factory = Factory(1_000);
            var source = new EvSwallow { Run = () => factory.MapTo<GwNodeDto>(Complete(9)) };

            Stopped(() => Mapper.MapTo<EvSwallowDto>(source));
            Stopped(() => ((IEnumerable)new List<EvSwallow> { source }).MapTo<EvSwallowDto>());

            Assert.Equal("f", Mapper.MapTo<EvSwallowDto>(new EvSwallow())!.Fire);
            Assert.Equal("f", factory.MapTo<EvSwallowDto>(new EvSwallow())!.Fire);
        }

        [Fact]
        public void TheLimitMessageNamesBothWaysOut()
        {
            var core = Stopped(() => WithLimit(1_000, () => Mapper.MapTo<GwNodeDto>(Complete(9))));
            var factory = Stopped(() => Factory(1_000).MapTo<GwNodeDto>(Complete(9)));

            foreach (var message in new[] { core.Message, factory.Message })
            {
                Assert.Contains("Mapper.MaxObjectsPerCall", message);
                Assert.Contains("MapperOptions.MaxObjectsPerCall", message);
                Assert.Contains("PreserveReferences", message);
            }
        }

        public class EvScalars
        {
            public int Id { get; set; }
            public EvItem? Item { get; set; }
            public List<int> Numbers { get; set; } = new();
        }

        public class EvScalarsDto { public int Id { get; set; } public int ItemX { get; set; } }

        public class EvNumbersDto { public int Id { get; set; } public List<long> Numbers { get; set; } = new(); }

        [Fact]
        public void AMapIntoScalarsFitsTheSmallestLimitAndAMapWithACollectionStillCounts()
        {
            var source = new EvScalars { Id = 1, Item = new EvItem { X = 7 }, Numbers = Enumerable.Range(0, 20).ToList() };

            // Into scalars only the destination is built, so the smallest limit maps it, call after call.
            for (var i = 0; i < 1_000; i++)
            {
                Assert.Equal(7, WithLimit(1, () => Mapper.MapTo<EvScalarsDto>(source))!.ItemX);
                Assert.Equal(7, WithLimit(1, () => source.MapTo<EvScalars, EvScalarsDto>())!.ItemX);
            }

            // A collection member is still counted on both doors.
            Stopped(() => WithLimit(10, () => Mapper.MapTo<EvNumbersDto>(source)));
            Stopped(() => WithLimit(10, () => source.MapTo<EvScalars, EvNumbersDto>()));
            Assert.Equal(20, Mapper.MapTo<EvNumbersDto>(source)!.Numbers.Count);

            // A limit reached inside, and swallowed by a getter, still ends a map into scalars.
            // Each pair is mapped once first, so the maps below are the warm ones.
            Assert.NotNull(new GwHook().MapTo<GwHook, GwHookDto>());
            Assert.NotNull(Mapper.MapTo<GwHookDto>(new GwHook()));
            Assert.Equal("f", new EvSwallow().MapTo<EvSwallow, EvSwallowDto>()!.Fire);
            var dense = Complete(12);
            var hook = new GwHook
            {
                Run = () =>
                {
                    try { Mapper.MapTo<GwNodeDto>(dense); }
                    catch (InvalidOperationException) { }
                },
            };
            Stopped(() => WithLimit(20_000, () => hook.MapTo<GwHook, GwHookDto>()));
            Stopped(() => WithLimit(20_000, () => Mapper.MapTo<GwHookDto>(hook)));

            var swallow = new EvSwallow { Run = () => Factory(1_000).MapTo<GwNodeDto>(Complete(9)) };
            Stopped(() => swallow.MapTo<EvSwallow, EvSwallowDto>());
        }

        public class EvPair { public EvItem? Item { get; set; } }

        public class EvPairDto { public EvItemDto? Item { get; set; } }

        /// <summary>A plain source whose getter starts two maps, each building two objects.</summary>
        public class EvGetterMaps
        {
            public static bool On;

            public int Id { get; set; }

            public string? Fire
            {
                get
                {
                    if (On)
                    {
                        Mapper.MapTo<EvPairDto>(new EvPair { Item = new EvItem() });
                        Mapper.MapTo<EvPairDto>(new EvPair { Item = new EvItem() });
                    }

                    return "f";
                }
            }
        }

        public class EvGetterMapsDto { public int Id { get; set; } public string? Fire { get; set; } }

        [Fact]
        public void MapsAGetterStartsShareTheCountOfAMapIntoScalars()
        {
            // Mapped once with the getter idle, so the maps below are the warm ones.
            EvGetterMaps.On = false;
            Assert.NotNull(Mapper.MapTo<EvGetterMapsDto>(new EvGetterMaps()));
            Assert.NotNull(new EvGetterMaps().MapTo<EvGetterMaps, EvGetterMapsDto>());

            EvGetterMaps.On = true;
            try
            {
                // Each map the getter starts fits in 3; together they build 4.
                Stopped(() => WithLimit(3, () => Mapper.MapTo<EvGetterMapsDto>(new EvGetterMaps())));
                Stopped(() => WithLimit(3, () => new EvGetterMaps().MapTo<EvGetterMaps, EvGetterMapsDto>()));

                // The plain root is still the caller's, so 4 is enough.
                Assert.Equal("f", WithLimit(4, () => Mapper.MapTo<EvGetterMapsDto>(new EvGetterMaps()))!.Fire);
                Assert.Equal("f", WithLimit(4, () => new EvGetterMaps().MapTo<EvGetterMaps, EvGetterMapsDto>())!.Fire);
            }
            finally
            {
                EvGetterMaps.On = false;
            }
        }

        /// <summary>A source whose getter maps the same source into the same destination again.</summary>
        public class EvEcho
        {
            public static int Depth;

            public EvEcho? Next { get; set; }

            public string? Echo
            {
                get
                {
                    if (Depth >= 200) return "deep";
                    Depth++;
                    return Mapper.MapTo<EvEchoDto>(this)?.Echo ?? "stopped";
                }
            }
        }

        public class EvEchoDto { public string? Echo { get; set; } }

        [Fact]
        public void AGetterMappingItsOwnSourceIntoScalarsIsStoppedByDepth()
        {
            Assert.NotNull(Mapper.MapTo<EvEchoDto>(new EvEcho()));
            Assert.NotNull(new EvEcho().MapTo<EvEcho, EvEchoDto>());

            EvEcho.Depth = 0;
            Assert.Equal("stopped", Mapper.MapTo<EvEchoDto>(new EvEcho())!.Echo);
            Assert.InRange(EvEcho.Depth, 1, Mapper.MaxDepth);

            EvEcho.Depth = 0;
            Assert.Equal("stopped", new EvEcho().MapTo<EvEcho, EvEchoDto>()!.Echo);
            Assert.InRange(EvEcho.Depth, 1, Mapper.MaxDepth);
        }

        public class EvStructSource
        {
            public List<EvItem>? A { get; set; }
            public List<EvItem>? B { get; set; }
        }

        public struct EvStructDto
        {
            public List<EvItemDto>? A { get; set; }
            public List<EvItemDto>? B { get; set; }
        }

        [Fact]
        public void AFactoryMapIntoAStructCountsItsCollectionsWarmOrCold()
        {
            static EvStructSource Full() => new() { A = new List<EvItem> { new() }, B = new List<EvItem> { new() } };

            // The struct and the two items it holds are three.
            Stopped(() => Factory(2).MapTo<EvStructDto>(Full()));

            var factory = Factory(2);
            Assert.Empty(factory.MapTo<EvStructDto>(new EvStructSource { A = new(), B = new() }).A!);
            Stopped(() => factory.MapTo<EvStructDto>(Full()));
            Assert.Single(Factory(3).MapTo<EvStructDto>(Full()).B!);
        }

        public class EvPoint
        {
            public EvPoint(int x) { X = x; }

            public int X { get; }
        }

        [Fact]
        public void ADictionaryMappedThroughAConstructorIsCounted()
        {
            var hook = new GwHook
            {
                Run = () =>
                {
                    Mapper.MapTo<EvPoint>(new Dictionary<string, object?> { ["x"] = 1 });
                    Mapper.MapTo<EvPoint>(new Dictionary<string, object?> { ["x"] = 2 });
                },
            };

            Stopped(() => WithLimit(1, () => Mapper.Map(hook, new GwHookDto())));
            Assert.Equal("f", WithLimit(2, () => Mapper.Map(hook, new GwHookDto())).Fire);
        }

        private static object? Unwrap(object? mapped) => mapped is IList list ? list[0] : mapped;
    }
}
