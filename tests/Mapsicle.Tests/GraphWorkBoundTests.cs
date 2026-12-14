using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static Mapsicle.Tests.GraphWorkBoundTests;

namespace Mapsicle.Tests
{
    /// <summary>
    /// The work one call does on a densely linked graph. A repeat on the current path is refused,
    /// but every other path is mapped, and a graph can hold far more paths than objects. These
    /// count the objects built, never the time taken.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class GraphWorkBoundTests
    {
        // Nine nodes that each link the other eight: 109,601 simple paths from one of them.
        internal const int NineNodeCopies = 109_601;

        // What one map of them costs: one for each copy and one for each link refused as a repeat.
        // Each copy has eight links, and every copy but the first was built by one of them.
        internal const int NineNodeCost = 8 * NineNodeCopies + 1;

        public enum Door
        {
            CoreUntyped,
            CoreTyped,
            CoreOnto,
            CoreList,
            CoreTypedList,
            FactoryUntyped,
            FactoryOnto,
            FactoryList,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        public static IEnumerable<object[]> SharedDoors() =>
            new[] { Door.CoreOnto, Door.CoreList, Door.CoreTypedList, Door.FactoryOnto, Door.FactoryList }.Select(door => new object[] { door });

        public class GwNode { public string Name { get; set; } = ""; public List<GwNode> Links { get; set; } = new(); }

        public class GwNodeDto
        {
            public static int Built;
            public GwNodeDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<GwNodeDto> Links { get; set; } = new();
        }

        /// <summary>Cannot reach its own type, but holds one that can.</summary>
        public class GwWrap { public GwNode? Node { get; set; } }

        public class GwWrapDto { public GwNodeDto? Node { get; set; } }

        /// <summary>Several roots in one object, for the doors that map onto it.</summary>
        public class GwPair { public GwNode? A { get; set; } public GwNode? B { get; set; } public GwNode? C { get; set; } }

        public class GwPairDto { public GwNodeDto? A { get; set; } public GwNodeDto? B { get; set; } public GwNodeDto? C { get; set; } }

        public class GwItem { public string Name { get; set; } = ""; public GwOwner? Owner { get; set; } }
        public class GwOwner { public string Name { get; set; } = ""; public List<GwItem> Items { get; set; } = new(); }

        public class GwItemDto
        {
            public static int Built;
            public GwItemDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public GwOwnerDto? Owner { get; set; }
        }

        public class GwOwnerDto
        {
            public static int Built;
            public GwOwnerDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<GwItemDto> Items { get; set; } = new();
        }

        /// <summary>Lists of lists: the inner lists are the items of the outer one.</summary>
        public class GwNested { public List<List<GwNode>> Groups { get; set; } = new(); }

        public class GwNestedDto { public List<List<GwNodeDto>> Groups { get; set; } = new(); }

        /// <summary>A destination collection built from the mapped items through its constructor.</summary>
        public class GwSetHolder { public List<GwNode> Nodes { get; set; } = new(); }

        public class GwSetHolderDto { public HashSet<GwNodeDto>? Nodes { get; set; } }

        public class GwSetNodeDto
        {
            public static int Built;
            public GwSetNodeDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public HashSet<GwSetNodeDto>? Links { get; set; }
        }

        /// <summary>A struct holding a node: a list element of any shape shares the call's count.</summary>
        public struct GwBox { public GwNode? Node { get; set; } }

        public struct GwBoxDto { public GwNodeDto? Node { get; set; } }

        public class GwHolder<T> { public List<T> Items { get; set; } = new(); }

        public class GwHolderDto<T> { public List<T> Items { get; set; } = new(); }

        public enum Shape { ListOfLists, ListOfDictionaries, ListOfStructs }

        public static IEnumerable<object[]> ShapeDoors() =>
            from shape in Enum.GetValues(typeof(Shape)).Cast<Shape>()
            from door in new[] { Door.CoreUntyped, Door.CoreOnto, Door.CoreList, Door.FactoryUntyped, Door.FactoryOnto, Door.FactoryList }
            select new object[] { shape, door };

        private static object ElementsThrough<TSource, TDest>(Door door, List<TSource> items, IMapperInstance factory) => door switch
        {
            // As object: a list passed as itself picks the collection overload, which maps each
            // element to the type named instead of the list.
            Door.CoreUntyped => Mapper.MapTo<List<TDest>>((object)items)!,
            Door.CoreOnto => new GwHolder<TSource> { Items = items }.Map(new GwHolderDto<TDest>()),
            Door.CoreList => ((IEnumerable)items).MapTo<TDest>(),
            Door.FactoryUntyped => factory.MapTo<List<TDest>>((object)items)!,
            Door.FactoryOnto => factory.Map(new GwHolder<TSource> { Items = items }, new GwHolderDto<TDest>()),
            Door.FactoryList => factory.MapTo<TDest>((IEnumerable)items),
            _ => throw new ArgumentOutOfRangeException(nameof(door)),
        };

        /// <summary>Runs user code during a map, as a getter can.</summary>
        public class GwHook
        {
            [IgnoreMap] public Action? Run { get; set; }
            public GwHook? Next { get; set; }
            public string? Fire { get { Run?.Invoke(); return "f"; } }
        }

        public class GwHookDto { public string? Fire { get; set; } }

        /// <summary>n nodes, each linking to every other one.</summary>
        internal static GwNode Complete(int n)
        {
            var nodes = Enumerable.Range(0, n).Select(i => new GwNode { Name = "n" + i }).ToArray();
            foreach (var from in nodes)
            {
                foreach (var to in nodes)
                {
                    if (from != to) from.Links.Add(to);
                }
            }

            return nodes[0];
        }

        /// <summary>A chain of diamonds: 2^levels paths from the top to the end, and no cycle.</summary>
        internal static GwNode Ladder(int levels)
        {
            var join = new GwNode { Name = "end" };
            for (var i = levels - 1; i >= 0; i--)
            {
                var a = new GwNode { Name = "a" + i, Links = { join } };
                var b = new GwNode { Name = "b" + i, Links = { join } };
                join = new GwNode { Name = "j" + i, Links = { a, b } };
            }

            return join;
        }

        internal static IMapperInstance Factory(int? limit) =>
            MapperFactory.Create(limit is int l ? new MapperOptions { MaxObjectsPerCall = l } : null);

        /// <summary>
        /// Maps the roots in one call. The single-object doors are given one root; the others take
        /// them all, as list items or as the members of one object mapped onto a destination.
        /// </summary>
        internal static List<GwNodeDto?> Through(Door door, IReadOnlyList<GwNode> roots, int? limit, IMapperInstance? factory = null)
        {
            factory ??= Factory(limit);
            var pair = new GwPair { A = roots[0], B = roots.ElementAtOrDefault(1), C = roots.ElementAtOrDefault(2) };
            switch (door)
            {
                case Door.CoreUntyped: return new List<GwNodeDto?> { Mapper.MapTo<GwNodeDto>(roots.Single()) };
                case Door.CoreTyped: return new List<GwNodeDto?> { roots.Single().MapTo<GwNode, GwNodeDto>() };
                case Door.CoreOnto: return Unpair(pair.Map(new GwPairDto()));
                case Door.CoreList: return ((IEnumerable)roots.ToList()).MapTo<GwNodeDto>().ToList<GwNodeDto?>();
                case Door.CoreTypedList: return roots.ToList().MapTo<GwNode, GwNodeDto>().ToList<GwNodeDto?>();
                case Door.FactoryUntyped: return new List<GwNodeDto?> { factory.MapTo<GwNodeDto>(roots.Single()) };
                case Door.FactoryOnto: return Unpair(factory.Map(pair, new GwPairDto()));
                case Door.FactoryList: return factory.MapTo<GwNodeDto>((IEnumerable)roots.ToList()).ToList<GwNodeDto?>();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        internal static List<GwNodeDto?> Unpair(GwPairDto dto) => new[] { dto.A, dto.B, dto.C }.Where(node => node != null).ToList();

        /// <summary>Runs with the core's limit set; the factory's comes through its options.</summary>
        internal static T WithLimit<T>(int? limit, Func<T> map)
        {
            var saved = Mapper.MaxObjectsPerCall;
            if (limit is int l) Mapper.MaxObjectsPerCall = l;
            try
            {
                return map();
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        /// <summary>
        /// The nodes a stopped call built. Each copy costs one unit, and so does each link refused
        /// as a repeat. Every link builds a copy or is refused, so in nine nodes that each link
        /// the other eight a copy costs about eight.
        /// </summary>
        internal static void BuiltAbout(int units, int perNode, int built) =>
            Assert.InRange(built, units / perNode - 20, units / perNode + 20);

        internal static InvalidOperationException Stopped(Action map)
        {
            var thrown = Assert.ThrowsAny<Exception>(map);
            while (thrown is AggregateException aggregate) thrown = aggregate.InnerExceptions[0];
            var stopped = Assert.IsAssignableFrom<InvalidOperationException>(thrown);
            Assert.Contains("MaxObjectsPerCall", stopped.Message);
            return stopped;
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void NineNodesThatEachLinkTheOthersMapAsBeforeUnderTheDefault(Door door)
        {
            // Each path a copy, the same as 2.6.1.
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { Complete(9) }, null)[0];

            Assert.Equal(8, dto!.Links.Count);
            Assert.Equal(NineNodeCopies, GwNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ALeafSharedByTwoParentsIsStillCopiedForEach(Door door)
        {
            var leaf = new GwNode { Name = "leaf" };
            var root = new GwNode { Name = "root", Links = { new GwNode { Name = "a", Links = { leaf } }, new GwNode { Name = "b", Links = { leaf } } } };
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { root }, null)[0]!;

            Assert.Equal(5, GwNodeDto.Built);
            Assert.Equal("leaf", dto.Links[0].Links[0].Name);
            Assert.NotSame(dto.Links[0].Links[0], dto.Links[1].Links[0]);
        }

        [Theory]
        [MemberData(nameof(SharedDoors))]
        public void TheRootsOfOneCallShareOneCount(Door door)
        {
            // Three entries for the same nine nodes. Each fits the limit alone, all three do not:
            // one call, so one count, not three.
            var root = Complete(9);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => Through(door, new[] { root, root, root }, 250_000)));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(SharedDoors))]
        public void RootsUnderTheLimitTogetherMapWhole(Door door)
        {
            var root = Complete(9);
            GwNodeDto.Built = 0;

            // Each root costs what one map of the nine costs, and a root built costs nothing more as
            // an element of the list.
            const int limit = 3 * NineNodeCost;
            var dtos = WithLimit(limit, () => Through(door, new[] { root, root, root }, limit));

            Assert.Equal(3, dtos.Count);
            Assert.Equal(3 * NineNodeCopies, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACompiledListLoopSharesOneCount(bool factory)
        {
            // The wrapper cannot reach its own type, so the list runs a compiled loop over it.
            var root = Complete(9);
            var wraps = new List<GwWrap> { new() { Node = root }, new() { Node = root }, new() { Node = root } };
            var mapper = Factory(250_000);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => factory ? mapper.MapTo<GwWrapDto>((IEnumerable)wraps) : ((IEnumerable)wraps).MapTo<GwWrapDto>()));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(99, false)]
        [InlineData(100, true)]
        public void ItemsThatShareAnOwnerCountEachCopy(int items, bool throws)
        {
            // Each item copies the owner, and the owner copies every other item: n(n + 1) objects,
            // and n more units for the item each owner's list refuses as a repeat.
            var owner = new GwOwner { Name = "o" };
            for (var i = 0; i < items; i++) owner.Items.Add(new GwItem { Name = "i" + i, Owner = owner });
            GwItemDto.Built = 0;
            GwOwnerDto.Built = 0;

            List<GwItemDto> Map() => WithLimit(10_000, () => owner.Items.MapTo<GwItem, GwItemDto>());

            if (throws)
            {
                Stopped(() => Map());
                Assert.InRange(GwItemDto.Built + GwOwnerDto.Built, 9_850, 10_000);
            }
            else
            {
                Assert.Equal(items, Map().Count);
                Assert.Equal(items * (items + 1), GwItemDto.Built + GwOwnerDto.Built);
            }
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void EachCallHasACountOfItsOwn(Door door)
        {
            var root = Complete(9);
            GwNodeDto.Built = 0;

            WithLimit(NineNodeCost, () =>
            {
                for (var call = 0; call < 3; call++) Assert.NotNull(Through(door, new[] { root }, NineNodeCost)[0]);
                return 0;
            });

            Assert.Equal(3 * NineNodeCopies, GwNodeDto.Built);
        }

        [Fact]
        public void MapsAGetterStartsShareTheCallsCountInTheCore()
        {
            var root = Complete(9);
            var hook = new GwHook
            {
                Run = () =>
                {
                    for (var i = 0; i < 3; i++) Mapper.MapTo<GwNodeDto>(root);
                },
            };
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => Mapper.MapTo<GwHookDto>(hook)));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Fact]
        public void ParallelBodiesUnderAFactoryCallShareItsCount()
        {
            var factory = Factory(250_000);
            var root = Complete(9);
            var hook = new GwHook { Run = () => Parallel.For(0, 3, _ => factory.MapTo<GwNodeDto>(root)) };
            GwNodeDto.Built = 0;

            Stopped(() => factory.MapTo<GwHookDto>(hook));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Fact]
        public void TasksUnderAFactoryCallShareItsCount()
        {
            var factory = Factory(250_000);
            var root = Complete(9);
            var hook = new GwHook
            {
                Run = () =>
                {
                    for (var i = 0; i < 3; i++) Task.Run(() => factory.MapTo<GwNodeDto>(root)).GetAwaiter().GetResult();
                },
            };
            GwNodeDto.Built = 0;

            Stopped(() => factory.MapTo<GwHookDto>(hook));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreOnto)]
        [InlineData(Door.CoreList)]
        [InlineData(Door.FactoryOnto)]
        [InlineData(Door.FactoryList)]
        public void ListsOfListsShareOneCount(Door door)
        {
            // Each inner list fits the limit alone; the outer list holds three of them.
            var root = Complete(9);
            var groups = new List<List<GwNode>> { new() { root }, new() { root }, new() { root } };
            var factory = Factory(250_000);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => door switch
            {
                Door.CoreOnto => (object)new GwNested { Groups = groups }.Map(new GwNestedDto()),
                Door.CoreList => ((IEnumerable)groups).MapTo<List<GwNodeDto>>(),
                Door.FactoryOnto => factory.Map(new GwNested { Groups = groups }, new GwNestedDto()),
                Door.FactoryList => factory.MapTo<List<GwNodeDto>>((IEnumerable)groups),
                _ => throw new ArgumentOutOfRangeException(nameof(door)),
            }));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void AListOfListsThroughTheObjectDoorSharesOneCount(Door door)
        {
            var root = Complete(9);
            object groups = new List<List<GwNode>> { new() { root }, new() { root }, new() { root } };
            var factory = Factory(250_000);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => door == Door.CoreUntyped
                ? Mapper.MapTo<List<List<GwNodeDto>>>(groups)
                : factory.MapTo<List<List<GwNodeDto>>>(groups)));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.CoreOnto)]
        [InlineData(Door.FactoryUntyped)]
        [InlineData(Door.FactoryOnto)]
        public void TheLimitIsNotSwallowedByACollectionBuiltFromItsItems(Door door)
        {
            // HashSet is built by handing it the mapped items. A failure there falls back to null
            // with a log line, and the limit thrown while mapping the items must not.
            var nodes = new List<GwNode> { Complete(12) };
            var factory = Factory(20_000);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => door switch
            {
                Door.CoreUntyped => (object?)Mapper.MapTo<HashSet<GwNodeDto>>((object)nodes),
                Door.CoreOnto => new GwSetHolder { Nodes = nodes }.Map(new GwSetHolderDto()),
                Door.FactoryUntyped => factory.MapTo<HashSet<GwNodeDto>>((object)nodes),
                Door.FactoryOnto => factory.Map(new GwSetHolder { Nodes = nodes }, new GwSetHolderDto()),
                _ => throw new ArgumentOutOfRangeException(nameof(door)),
            }));

            BuiltAbout(20_000, 11, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.CoreTyped)]
        [InlineData(Door.FactoryUntyped)]
        public void TheLimitIsNotSwallowedByANestedSetMember(Door door)
        {
            var root = Complete(12);
            var factory = Factory(20_000);
            GwSetNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => door switch
            {
                Door.CoreUntyped => Mapper.MapTo<GwSetNodeDto>(root),
                Door.CoreTyped => root.MapTo<GwNode, GwSetNodeDto>(),
                Door.FactoryUntyped => factory.MapTo<GwSetNodeDto>(root),
                _ => throw new ArgumentOutOfRangeException(nameof(door)),
            }));

            BuiltAbout(20_000, 11, GwSetNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(ShapeDoors))]
        public void ElementsOfAnyShapeShareOneCount(Shape shape, Door door)
        {
            // Three elements, each holding the same nine nodes: each fits the limit alone, all
            // three do not. Whether an element's type can reach a node is not asked.
            var root = Complete(9);
            var factory = Factory(250_000);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => shape switch
            {
                Shape.ListOfLists => ElementsThrough<List<GwNode>, List<GwNodeDto>>(
                    door, new List<List<GwNode>> { new() { root }, new() { root }, new() { root } }, factory),
                Shape.ListOfDictionaries => ElementsThrough<Dictionary<string, GwNode>, Dictionary<string, GwNodeDto>>(
                    door, new List<Dictionary<string, GwNode>> { new() { ["a"] = root }, new() { ["b"] = root }, new() { ["c"] = root } }, factory),
                _ => ElementsThrough<GwBox, GwBoxDto>(
                    door, new List<GwBox> { new() { Node = root }, new() { Node = root }, new() { Node = root } }, factory),
            }));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        [Fact]
        public void ALimitSwallowedInsideTheCallStillEndsItInTheCore()
        {
            // A getter catches the limit its own map reached. The call still ends in it, not in a
            // partial result.
            var dense = Complete(12);
            var swallowed = 0;
            var hook = new GwHook
            {
                Run = () =>
                {
                    try { Mapper.MapTo<GwNodeDto>(dense); }
                    catch (InvalidOperationException) { swallowed++; }
                },
            };
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => Mapper.MapTo<GwHookDto>(hook)));

            Assert.Equal(1, swallowed);
            BuiltAbout(20_000, 11, GwNodeDto.Built);

            // The next call on the thread starts clean.
            GwNodeDto.Built = 0;
            Assert.NotNull(Mapper.MapTo<GwNodeDto>(Complete(9)));
            Assert.Equal(NineNodeCopies, GwNodeDto.Built);
        }

        [Fact]
        public void ALimitSwallowedFromATaskStillEndsTheFactoryCall()
        {
            // The limit trips on a pool thread, inside a task, and its caller swallows the
            // AggregateException. The call it ran under still ends in the limit.
            var factory = Factory(20_000);
            var dense = Complete(12);
            var swallowed = 0;
            var hook = new GwHook
            {
                Run = () =>
                {
                    try { Task.Run(() => factory.MapTo<GwNodeDto>(dense)).Wait(); }
                    catch (AggregateException) { swallowed++; }
                },
            };
            GwNodeDto.Built = 0;

            Stopped(() => factory.MapTo<GwHookDto>(hook));

            Assert.Equal(1, swallowed);
            BuiltAbout(20_000, 11, GwNodeDto.Built);

            GwNodeDto.Built = 0;
            Assert.NotNull(Factory(NineNodeCost).MapTo<GwNodeDto>(Complete(9)));
            Assert.Equal(NineNodeCopies, GwNodeDto.Built);
        }

        [Fact]
        public void TheArrayDoorSharesOneCount()
        {
            var root = Complete(9);
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => ((IEnumerable)new List<GwNode> { root, root, root }).MapToArray<GwNodeDto>()));

            BuiltAbout(250_000, 8, GwNodeDto.Built);
        }

        /// <summary>A setter that maps, which the dictionary door reaches by reflection.</summary>
        public class GwDictionaryHook
        {
            public static GwNode? Graph;

            public string Name { get => ""; set => Mapper.MapTo<GwNodeDto>(Graph); }
        }

        [Fact]
        public void TheDictionaryDoorOpensTheCallAndALimitInsideAReflectedSetterReachesTheCaller()
        {
            GwDictionaryHook.Graph = Complete(12);
            GwNodeDto.Built = 0;
            try
            {
                Stopped(() => WithLimit(20_000, () => new Dictionary<string, object?> { ["Name"] = "x" }.MapTo<GwDictionaryHook>()));

                BuiltAbout(20_000, 11, GwNodeDto.Built);
            }
            finally
            {
                GwDictionaryHook.Graph = null;
            }
        }

        [Fact]
        public void ALimitBelowOneKeepsTheDefault()
        {
            var saved = Mapper.MaxObjectsPerCall;
            try
            {
                Mapper.MaxObjectsPerCall = 0;
                Assert.Equal(1_000_000, Mapper.MaxObjectsPerCall);
                Mapper.MaxObjectsPerCall = -1;
                Assert.Equal(1_000_000, Mapper.MaxObjectsPerCall);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }

            Assert.Equal(1_000_000, new MapperOptions { MaxObjectsPerCall = 0 }.MaxObjectsPerCall);
            Assert.Equal(1_000_000, new MapperOptions { MaxObjectsPerCall = -5 }.MaxObjectsPerCall);
        }
    }

    /// <summary>
    /// Graphs with far more paths than objects. Before MaxObjectsPerCall these did not return, so they
    /// are a class of their own: the red run leaves them out.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class DenseGraphStopTests
    {
        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void TwelveNodesThatEachLinkTheOthersStopAtTheLimit(Door door)
        {
            // Over a billion paths. This ran until the process gave out. The limit is checked
            // before each object and each element, so the call stops at the limit.
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => Through(door, new[] { Complete(12) }, 20_000)));

            BuiltAbout(20_000, 11, GwNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void ALadderOfDiamondsWithNoCycleStopsAtTheLimit(Door door)
        {
            // 2^30 paths to the end node, every one of them a new copy, and no repeat on any path.
            GwNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => Through(door, new[] { Ladder(30) }, 20_000)));

            // A join costs three, itself and its two links; the nodes under it two.
            BuiltAbout(20_000, 1, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void TwelveNodesStopAtTheDefaultLimit(Door door)
        {
            GwNodeDto.Built = 0;

            Stopped(() => Through(door, new[] { Complete(12) }, null));

            BuiltAbout(1_000_000, 11, GwNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.CoreTyped)]
        [InlineData(Door.CoreList)]
        public void TheBoundedCacheStopsAtTheLimitToo(Door door)
        {
            var saved = Mapper.UseLruCache;
            Mapper.UseLruCache = true;
            try
            {
                GwNodeDto.Built = 0;

                Stopped(() => WithLimit(20_000, () => Through(door, new[] { Complete(12) }, 20_000)));

                BuiltAbout(20_000, 11, GwNodeDto.Built);
            }
            finally
            {
                Mapper.UseLruCache = saved;
            }
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void AStoppedCallLeavesTheNextOneWhole(Door door)
        {
            // The throw comes deep in the ladder, with the levels above it on the path. Left there,
            // the next map of a lower part would see its top as a repeat and get null.
            var factory = Factory(20_000);
            var ladder = Ladder(30);
            var lower = ladder;
            for (var level = 0; level < 25; level++) lower = lower.Links[0].Links[0];

            WithLimit(20_000, () =>
            {
                Stopped(() => Through(door, new[] { ladder }, 20_000, factory));
                Stopped(() => Through(door, new[] { ladder }, 20_000, factory));

                // Five levels: 3 + 2c each, from 1 at the end.
                GwNodeDto.Built = 0;
                var dto = Through(door, new[] { lower }, 20_000, factory)[0];
                Assert.Equal("j25", dto!.Name);
                Assert.Equal(125, GwNodeDto.Built);
                return 0;
            });
        }
    }
}
