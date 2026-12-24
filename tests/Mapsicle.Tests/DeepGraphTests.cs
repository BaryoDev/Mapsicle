using System.Collections;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// A graph with no cycle in it comes back whole, or the call throws. It never comes back short.
    /// </summary>
    /// <remarks>
    /// Past 10,000 levels, or where the thread's stack was nearly used up, the mapper returned null
    /// for the rest of the graph and said so only to a logger: a 30,000 element chain came back
    /// holding 1,233 elements on a 1 MB thread. Past MaxDepth, the items of a list of objects that
    /// cannot reach their own type came back as nulls at any depth of stack.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class DeepGraphTests
    {
        public const int Deep = 30_000;
        private const int Small = 256 * 1024;
        private const int Usual = 1024 * 1024;
        private const int Large = 256 * 1024 * 1024;

        public class DgNode { public int Value { get; set; } public DgNode? Next { get; set; } }
        public class DgNodeDto { public int Value { get; set; } public DgNodeDto? Next { get; set; } }
        public record DgLink(int Value, DgLink? Next);
        public record DgLinkDto(int Value, DgLinkDto? Next);

        public class DgTree { public int Value { get; set; } public List<DgTree> Kids { get; set; } = new(); }
        public class DgTreeList { public int Value { get; set; } public List<DgTreeList>? Kids { get; set; } }
        public class DgTreeArray { public int Value { get; set; } public DgTreeArray[]? Kids { get; set; } }
        public class DgTreeSet { public int Value { get; set; } public HashSet<DgTreeSet>? Kids { get; set; } }
        public class DgTreeFilled { public int Value { get; set; } public List<DgTreeFilled> Kids { get; } = new(); }
        public record DgTreeRecord(int Value, List<DgTreeRecord>? Kids);
        public class DgIndex { public int Value { get; set; } public Dictionary<string, DgIndex> Kids { get; set; } = new(); }
        public class DgIndexDto { public int Value { get; set; } public Dictionary<string, DgIndexDto>? Kids { get; set; } }

        public class DgCity { public string? Name { get; set; } }
        public class DgCityDto { public string? Name { get; set; } }
        public class DgOrder { public int Id { get; set; } public DgCity? City { get; set; } }
        public class DgOrderDto { public int Id { get; set; } public DgCityDto? City { get; set; } }
        public class DgStage { public DgStage? Next { get; set; } public List<DgOrder> Orders { get; set; } = new(); }
        public class DgStageList { public DgStageList? Next { get; set; } public List<DgOrderDto>? Orders { get; set; } }
        public class DgStageArray { public DgStageArray? Next { get; set; } public DgOrderDto[]? Orders { get; set; } }

        // Reads itself into a second type, which is another map of the same instance, not a cycle.
        public class DgPayload
        {
            public DgCity? City { get; set; }
            public DgPayloadBrief? Brief => this.MapTo<DgPayloadBrief>();
        }

        public class DgPayloadBrief { public DgCityDto? City { get; set; } }
        public class DgPayloadDto { public DgCityDto? City { get; set; } public DgPayloadBrief? Brief { get; set; } }
        public class DgCarrier { public DgCarrier? Next { get; set; } public DgPayload? Payload { get; set; } }
        public class DgCarrierDto { public DgCarrierDto? Next { get; set; } public DgPayloadDto? Payload { get; set; } }

        public class DgLoop { public int Value { get; set; } public DgLoop? Next { get; set; } }
        public class DgLoopDto { public int Value { get; set; } public DgLoopDto? Next { get; set; } }

        public class DgSwallower
        {
            private readonly DgNode _chain;
            public DgSwallower(DgNode chain) => _chain = chain;
            public string Read
            {
                get
                {
                    try { return _chain.MapTo<DgNodeDto>()!.Value.ToString(); }
                    catch (InvalidOperationException) { return "swallowed"; }
                }
            }
        }

        public class DgSwallowerDto { public string? Read { get; set; } }

        public class DgSetterMaps
        {
            public DgNodeDto? Mapped { get; private set; }
            public DgNode Chain { get => null!; set => Mapped = value.MapTo<DgNodeDto>(); }
        }

        public static DgNode Chain(int length)
        {
            DgNode? head = null;
            for (var i = length - 1; i >= 0; i--) head = new DgNode { Value = i, Next = head };
            return head!;
        }

        private static DgLink Links(int length)
        {
            DgLink? head = null;
            for (var i = length - 1; i >= 0; i--) head = new DgLink(i, head);
            return head!;
        }

        private static DgTree Tree(int depth)
        {
            DgTree? head = null;
            for (var i = depth - 1; i >= 0; i--)
            {
                var at = new DgTree { Value = i };
                if (head != null) at.Kids.Add(head);
                head = at;
            }

            return head!;
        }

        private static DgIndex Index(int depth)
        {
            DgIndex? head = null;
            for (var i = depth - 1; i >= 0; i--)
            {
                var at = new DgIndex { Value = i };
                if (head != null) at.Kids["kid"] = head;
                head = at;
            }

            return head!;
        }

        private static int Count<T>(T? head, Func<T, T?> next) where T : class
        {
            var count = 0;
            for (var at = head; at != null; at = next(at)) count++;
            return count;
        }

        private static int Count(DgNodeDto? head) => Count(head, n => n.Next);

        /// <summary>Each map of a graph a given number of levels deep, returning the levels mapped.</summary>
        private static readonly Dictionary<string, Func<int, int>> Doors = new()
        {
            ["object"] = n => Count(Chain(n).MapTo<DgNodeDto>()),
            ["typed"] = n => Count(Chain(n).MapTo<DgNode, DgNodeDto>()),
            ["record"] = n => Count(Links(n).MapTo<DgLinkDto>(), r => r.Next),
            ["typed record"] = n => Count(Links(n).MapTo<DgLink, DgLinkDto>(), r => r.Next),
            ["list"] = n => Count(((IEnumerable)new List<DgNode> { Chain(n) }).MapTo<DgNodeDto>()[0]),
            ["typed list"] = n => Count(((IEnumerable<DgNode>)new List<DgNode> { Chain(n) }).MapTo<DgNode, DgNodeDto>()[0]),
            ["array"] = n => Count(new[] { Chain(n) }.MapToArray<DgNodeDto>()[0]),
            ["existing"] = n => Count(Chain(n).Map(new DgNodeDto())),
            ["dictionary"] = n => Count(new Dictionary<string, object?> { ["Chain"] = Chain(n) }.MapTo<DgSetterMaps>()!.Mapped),
            ["tree of lists"] = n => Count(Tree(n).MapTo<DgTreeList>(), t => t.Kids!.FirstOrDefault()),
            ["tree of arrays"] = n => Count(Tree(n).MapTo<DgTreeArray>(), t => t.Kids!.FirstOrDefault()),
            ["tree of sets"] = n => Count(Tree(n).MapTo<DgTreeSet>(), t => t.Kids!.FirstOrDefault()),
            ["tree of filled lists"] = n => Count(Tree(n).MapTo<DgTreeFilled>(), t => t.Kids.FirstOrDefault()),
            ["tree of records"] = n => Count(Tree(n).MapTo<DgTreeRecord>(), t => t.Kids!.FirstOrDefault()),
            ["tree of dictionaries"] = n => Count(Index(n).MapTo<DgIndexDto>(), t => t.Kids!.Values.FirstOrDefault()),
            ["factory object"] = n => Count(MapperFactory.Create().MapTo<DgNodeDto>(Chain(n))),
            ["factory record"] = n => Count(MapperFactory.Create().MapTo<DgLinkDto>(Links(n)), r => r.Next),
            ["factory list"] = n => Count(MapperFactory.Create().MapTo<DgNodeDto>((IEnumerable)new List<DgNode> { Chain(n) })[0]),
            ["factory existing"] = n => Count(MapperFactory.Create().Map(Chain(n), new DgNodeDto())),
            ["factory tree of lists"] = n => Count(MapperFactory.Create().MapTo<DgTreeList>(Tree(n)), t => t.Kids!.FirstOrDefault()),
            ["factory tree of sets"] = n => Count(MapperFactory.Create().MapTo<DgTreeSet>(Tree(n)), t => t.Kids!.FirstOrDefault()),
            ["factory tree of dictionaries"] = n => Count(MapperFactory.Create().MapTo<DgIndexDto>(Index(n)), t => t.Kids!.Values.FirstOrDefault()),
            ["preserving object"] = n => Preserving(() => Count(Chain(n).MapTo<DgNodeDto>())),
            ["preserving tree of lists"] = n => Preserving(() => Count(Tree(n).MapTo<DgTreeList>(), t => t.Kids!.FirstOrDefault())),
            ["factory preserving object"] = n =>
                Count(MapperFactory.Create(new MapperOptions { PreserveReferences = true }).MapTo<DgNodeDto>(Chain(n))),
            ["bounded cache"] = n => WithLru(() => Count(Chain(n).MapTo<DgNodeDto>())),
        };

        public static IEnumerable<object[]> DoorNames() => Doors.Keys.Select(name => new object[] { name });

        private static int Preserving(Func<int> map)
        {
            Mapper.PreserveReferences = true;
            try { return map(); }
            finally { Mapper.PreserveReferences = false; }
        }

        private static int WithLru(Func<int> map)
        {
            Mapper.UseLruCache = true;
            try { return map(); }
            finally { Mapper.UseLruCache = false; }
        }

        /// <summary>Runs on a thread with a stack of this size, and hands back what it threw.</summary>
        private static Exception? On(int stackBytes, Action work)
        {
            Exception? thrown = null;
            var thread = new Thread(() => thrown = Record.Exception(work), stackBytes);
            thread.Start();
            thread.Join();
            return thrown;
        }

        private static void AssertTooDeep(Exception? thrown)
        {
            var tooDeep = Assert.IsAssignableFrom<InvalidOperationException>(thrown);
            Assert.StartsWith("[Mapsicle] The graph is too deep for this thread's stack", tooDeep.Message);
            Assert.Contains("nothing was returned", tooDeep.Message);
            Assert.Contains("larger stack", tooDeep.Message);
        }

        /// <summary>No field that outlives a call still holds something from the one that threw.</summary>
        private static void AssertThreadStateIsClean()
        {
            object? Read(string field) => typeof(Mapper).GetField(field, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);

            Assert.Equal(0, Read("_mappingDepth"));
            Assert.Equal(false, Read("_callHeld"));
            Assert.Equal(0, Read("_objectsInCall"));
            Assert.Equal(0, Read("_factoryCallsOpen"));
            Assert.Equal(false, Read("_preserving"));
            Assert.Null(Read("_limitHit"));
            Assert.Null(Read("_tripForCall"));
            Assert.Null(Read("_tripForFactory"));
            Assert.Empty((IEnumerable?)Read("_onPath") ?? Array.Empty<object>());
            Assert.Empty((IEnumerable?)Read("_stepsOnPath") ?? Array.Empty<object>());
            Assert.Empty((IEnumerable?)Read("_copies") ?? Array.Empty<object>());
        }

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void AGraphTooDeepForTheStackThrowsAndTheThreadStillMaps(string door)
        {
            Mapper.ClearCache();
            var map = Doors[door];
            var after = 0;

            var failure = On(Usual, () =>
            {
                AssertTooDeep(Record.Exception(() => map(Deep)));
                AssertThreadStateIsClean();
                after = map(200);
            });

            Assert.Null(failure);
            Assert.Equal(200, after);
        }

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void ASmallStackThrowsTooAndStillMapsAShallowGraph(string door)
        {
            Mapper.ClearCache();
            var map = Doors[door];
            var after = 0;

            var failure = On(Small, () =>
            {
                AssertTooDeep(Record.Exception(() => map(Deep)));
                AssertThreadStateIsClean();
                after = map(40);
            });

            Assert.Null(failure);
            Assert.Equal(40, after);
        }

        // One throw went past every level, which took 17 seconds on .NET 8 for a chain on an 8 MB stack.
        [Theory]
        [MemberData(nameof(DoorNames))]
        public void TheErrorComesOutOfADeepGraphInShortStretches(string door)
        {
            Mapper.ClearCache();

            Assert.Null(On(2 * Usual, () =>
            {
                // Deep enough for 8 MB: a thread can be given a finished one's larger stack.
                var (error, all, longest) = ThrowLength.Of(() => Doors[door](4 * Deep));

                AssertTooDeep(error);
                AssertThreadStateIsClean();
                Assert.True(all > 2_000, $"only {all:N0} frames deep");
                Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
            }));
        }

        public class DgGetter { public DgGetter? Below { get; set; } public DgGetterDto? Next => Below.MapTo<DgGetterDto>(); }
        public class DgGetterDto { public DgGetterDto? Next { get; set; } }

        [Fact]
        public void TheErrorComesOutInShortStretchesThroughAGetterThatMaps()
        {
            Mapper.ClearCache();
            var head = new DgGetter();
            for (var i = 1; i < 4 * Deep; i++) head = new DgGetter { Below = head };

            Assert.Null(On(2 * Usual, () =>
            {
                var (error, all, longest) = ThrowLength.Of(() => head.MapTo<DgGetterDto>());

                AssertTooDeep(error);
                Assert.True(all > 2_000, $"only {all:N0} frames deep");
                Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
            }));
        }

        public class DgMarked { public int Value { get; set; } public DgMarked? Next { get; set; } public int Last => Next is null ? throw new FormatException("the last one") : 0; }
        public class DgMarkedDto { public int Value { get; set; } public DgMarkedDto? Next { get; set; } public int Last { get; set; } }

        [Fact]
        public void AnErrorFromTheCallersOwnCodeIsThrownOnceAndKeepsItsWholeStack()
        {
            Mapper.ClearCache();
            var head = new DgMarked();
            for (var i = 1; i < 1_000; i++) head = new DgMarked { Value = i, Next = head };

            Assert.Null(On(Usual, () =>
            {
                var (error, all, longest) = ThrowLength.Of(() => head.MapTo<DgMarkedDto>());

                Assert.Equal("the last one", Assert.IsType<FormatException>(error).Message);
                Assert.Equal(all, longest);
                Assert.True(new System.Diagnostics.StackTrace(error!).FrameCount >= 1_000);
            }));
        }

        [Fact]
        public void TheObjectLimitComesOutOfADeepGraphInShortStretches()
        {
            Mapper.ClearCache();
            var limit = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = 2_500;
            try
            {
                Assert.Null(On(2 * Usual, () =>
                {
                    var (error, all, longest) = ThrowLength.Of(() => Chain(Deep).MapTo<DgNodeDto>());

                    Assert.Contains("MaxObjectsPerCall limit of 2,500", Assert.IsAssignableFrom<InvalidOperationException>(error).Message);
                    Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
                }));
            }
            finally
            {
                Mapper.MaxObjectsPerCall = limit;
            }
        }

        /// <summary>Maps 65 levels on a small stack, for <see cref="ColdProcess"/>.</summary>
        internal static string MapOnASmallStack(string door)
        {
            var length = 0;
            var thrown = On(Small, () => length = Doors[door](65));
            return thrown?.Message ?? length.ToString();
        }

        // The runtime starts a method on code whose frames are about three times the size. These
        // reached 61, 53 and 42 levels in a new process on .NET 8, and fewer on .NET 10, and any
        // test that ran earlier hid it.
        [Theory]
        [InlineData("tree of lists")]
        [InlineData("tree of sets")]
        [InlineData("preserving tree of lists")]
        public void TheFirstMapOfAProcessGoesAsDeepAsALaterOne(string door)
        {
            Assert.Equal("65", ColdProcess.Run(door));
        }

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void AStackThatHoldsTheGraphMapsAllOfIt(string door)
        {
            Mapper.ClearCache();
            var length = 0;

            Assert.Null(On(Large, () => length = Doors[door](Deep)));

            Assert.Equal(Deep, length);
        }

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void AGraphTwoHundredLevelsDeepMapsWhole(string door)
        {
            Mapper.ClearCache();
            var length = 0;

            Assert.Null(On(Usual, () => length = Doors[door](200)));

            Assert.Equal(200, length);
        }

        [Fact]
        public void ACycleStillReturnsOnASmallStack()
        {
            Mapper.ClearCache();
            var loop = new DgLoop { Value = 7 };
            loop.Next = new DgLoop { Value = 8, Next = loop };
            var lengths = new List<int>();

            Assert.Null(On(Small, () =>
            {
                lengths.Add(Count(loop.MapTo<DgLoopDto>(), n => n.Next));
                lengths.Add(Count(loop.MapTo<DgLoop, DgLoopDto>(), n => n.Next));
                lengths.Add(Count(MapperFactory.Create().MapTo<DgLoopDto>(loop), n => n.Next));
            }));

            Assert.Equal(new[] { 2, 2, 2 }, lengths);
        }

        private static DgStage Stages(int length)
        {
            DgStage? head = null;
            for (var i = length - 1; i >= 0; i--)
            {
                head = new DgStage { Next = head };
                for (var j = 0; j < 3; j++) head.Orders.Add(new DgOrder { Id = (i * 3) + j, City = new DgCity { Name = "c" + i } });
            }

            return head!;
        }

        // The loop takes one level for the whole list and had no instance to give past MaxDepth, so
        // the list was taken for a cycle: 169 of these 200 lists came back empty of real items.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ListsHeldPastMaxDepthKeepTheirItems(bool factory)
        {
            Mapper.ClearCache();
            var source = Stages(200);

            var listed = factory ? MapperFactory.Create().MapTo<DgStageList>(source) : source.MapTo<DgStageList>();
            var arrayed = factory ? MapperFactory.Create().MapTo<DgStageArray>(source) : source.MapTo<DgStageArray>();

            var id = 0;
            for (var at = listed; at != null; at = at.Next)
            {
                foreach (var order in at.Orders!) Assert.Equal((id++, "c" + ((id - 1) / 3)), (order.Id, order.City!.Name));
            }

            Assert.Equal(600, id);

            id = 0;
            for (var at = arrayed; at != null; at = at.Next)
            {
                foreach (var order in at.Orders!) Assert.Equal((id++, "c" + ((id - 1) / 3)), (order.Id, order.City!.Name));
            }

            Assert.Equal(600, id);
        }

        [Fact]
        public void AnInstanceMappedIntoASecondTypePastMaxDepthIsNotACycle()
        {
            Mapper.ClearCache();
            DgCarrier? head = null;
            for (var i = 0; i < 100; i++)
            {
                head = new DgCarrier { Next = head, Payload = new DgPayload { City = new DgCity { Name = "x" } } };
            }

            var whole = 0;
            for (var at = head!.MapTo<DgCarrierDto>(); at != null; at = at.Next)
            {
                if (at.Payload?.Brief?.City?.Name == "x") whole++;
            }

            Assert.Equal(100, whole);
        }

        // With MaxDepth raised, nothing was asked about the stack below it, and the process died.
        [Theory]
        [InlineData("object")]
        [InlineData("typed")]
        [InlineData("record")]
        [InlineData("tree of lists")]
        public void RaisingMaxDepthDoesNotTurnTheThrowIntoAnOverflow(string door)
        {
            Mapper.ClearCache();
            Mapper.MaxDepth = 1_000_000;
            try
            {
                AssertTooDeep(On(Usual, () => Doors[door](Deep)));

                var length = 0;
                Assert.Null(On(Usual, () => length = Doors[door](200)));
                Assert.Equal(200, length);
            }
            finally
            {
                Mapper.MaxDepth = 32;
            }
        }

        [Fact]
        public void RaisingTheFactorysMaxDepthDoesNotTurnTheThrowIntoAnOverflow()
        {
            var mapper = MapperFactory.Create(new MapperOptions { MaxDepth = 1_000_000 });

            AssertTooDeep(On(Usual, () => mapper.MapTo<DgNodeDto>(Chain(Deep))));

            var length = 0;
            Assert.Null(On(Usual, () => length = Count(mapper.MapTo<DgNodeDto>(Chain(200)))));
            Assert.Equal(200, length);
        }

        // A getter that catches the exception must not make the outer call look complete.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGetterThatSwallowsItDoesNotHideIt(bool factory)
        {
            Mapper.ClearCache();
            string? Map(int length)
            {
                var source = new DgSwallower(Chain(length));
                return (factory ? MapperFactory.Create().MapTo<DgSwallowerDto>(source) : source.MapTo<DgSwallowerDto>())!.Read;
            }

            string? shallow = null;
            var failure = On(Usual, () =>
            {
                AssertTooDeep(Record.Exception(() => Map(Deep)));
                AssertThreadStateIsClean();
                shallow = Map(50);
            });

            Assert.Null(failure);
            Assert.Equal("0", shallow);
        }

        [Fact]
        public async Task ItReachesTheCallerOfATask()
        {
            Mapper.ClearCache();

            // A pool thread's stack is 1.5 MB on every platform the tests run on, or 8 MB at most.
            var thrown = await Record.ExceptionAsync(() => Task.Run(() => Chain(200_000).MapTo<DgNodeDto>()));

            AssertTooDeep(thrown);
        }

        [Fact]
        public void AWideShallowGraphMapsOnASmallStack()
        {
            Mapper.ClearCache();
            var source = new DgTree();
            for (var i = 0; i < 100_000; i++) source.Kids.Add(new DgTree { Value = i });
            DgTreeList? mapped = null;

            Assert.Null(On(Small, () => mapped = source.MapTo<DgTreeList>()));

            Assert.Equal(100_000, mapped!.Kids!.Count);
            Assert.Equal(99_999, mapped.Kids[99_999].Value);
        }
    }
}
