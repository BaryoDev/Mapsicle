using System.Threading;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// Through the fluent mapper too, a graph with no cycle in it comes back whole or the call throws.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class FluentDeepGraphTests
    {
        private const int Deep = 30_000;
        private const int Usual = 1024 * 1024;
        private const int Large = 256 * 1024 * 1024;

        public class FdNode { public int Value { get; set; } public FdNode? Next { get; set; } }
        public class FdNodeDto { public int Value { get; set; } public FdNodeDto? Next { get; set; } }
        public record FdLink(int Value, FdLink? Next);
        public record FdLinkDto(int Value, FdLinkDto? Next);
        public class FdTree { public int Value { get; set; } public List<FdTree> Kids { get; set; } = new(); }
        public class FdTreeList { public int Value { get; set; } public List<FdTreeList>? Kids { get; set; } }
        public class FdTreeSet { public int Value { get; set; } public HashSet<FdTreeSet>? Kids { get; set; } }
        public class FdIndex { public int Value { get; set; } public Dictionary<string, FdIndex> Kids { get; set; } = new(); }
        public class FdIndexDto { public int Value { get; set; } public Dictionary<string, FdIndexDto>? Kids { get; set; } }

        public class FdCity { public string? Name { get; set; } }
        public class FdCityDto { public string? Name { get; set; } }
        public class FdOrder { public int Id { get; set; } public FdCity? City { get; set; } }
        public class FdOrderDto { public int Id { get; set; } public FdCityDto? City { get; set; } }
        public class FdOrderBrief { public int Id { get; set; } public FdCityDto? City { get; set; } }
        public class FdOrderTwice { public int Id { get; set; } public FdCityDto? City { get; set; } public FdOrderBrief? Brief { get; set; } }
        public class FdStage { public int Value { get; set; } public FdStage? Next { get; set; } public List<FdOrder> Orders { get; set; } = new(); public FdOrder? Main { get; set; } }
        public class FdStageDto { public int Value { get; set; } public FdStageDto? Next { get; set; } public List<FdOrderDto>? Orders { get; set; } public FdOrderTwice? Main { get; set; } }

        private static FdNode Chain(int length)
        {
            FdNode? head = null;
            for (var i = length - 1; i >= 0; i--) head = new FdNode { Value = i, Next = head };
            return head!;
        }

        private static FdLink Links(int length)
        {
            FdLink? head = null;
            for (var i = length - 1; i >= 0; i--) head = new FdLink(i, head);
            return head!;
        }

        private static FdTree Tree(int depth)
        {
            var head = new FdTree();
            for (var i = 1; i < depth; i++) head = new FdTree { Value = i, Kids = { head } };
            return head;
        }

        private static FdIndex Index(int depth)
        {
            var head = new FdIndex();
            for (var i = 1; i < depth; i++) head = new FdIndex { Value = i, Kids = { ["kid"] = head } };
            return head;
        }

        private static int Count<T>(T? head, Func<T, T?> next) where T : class
        {
            var count = 0;
            for (var at = head; at != null; at = next(at)) count++;
            return count;
        }

        private static IMapper With(Action<IMapperConfigurationExpression> configure) => new MapperConfiguration(configure).CreateMapper();

        private static readonly Dictionary<string, Func<int, int>> Doors = new()
        {
            ["convention"] = n => Count(With(_ => { }).Map<FdNodeDto>(Chain(n)), d => d.Next),
            ["configured"] = n => Count(With(Configure).Map<FdNodeDto>(Chain(n)), d => d.Next),
            ["typed"] = n => Count(With(Configure).Map<FdNode, FdNodeDto>(Chain(n)), d => d.Next),
            ["existing"] = n => Count(With(Configure).Map(Chain(n), new FdNodeDto()), d => d.Next),
            ["record"] = n => Count(With(c => c.CreateMap<FdLink, FdLinkDto>()).Map<FdLink, FdLinkDto>(Links(n)), d => d.Next),
            ["onto its own type"] = n => Count(With(c => c.CreateMap<FdNode, FdNode>()).Map<FdNode, FdNode>(Chain(n)), d => d.Next),
            ["list"] = n => Count(With(Configure).Map<List<FdNodeDto>>(new List<FdNode> { Chain(n) })![0], d => d.Next),
            ["tree of lists"] = n => Count(With(Configure).Map<FdTreeList>(Tree(n)), d => d.Kids!.FirstOrDefault()),
            ["tree of sets"] = n => Count(With(Configure).Map<FdTreeSet>(Tree(n)), d => d.Kids!.FirstOrDefault()),
            ["tree of dictionaries"] = n => Count(With(Configure).Map<FdIndexDto>(Index(n)), d => d.Kids!.Values.FirstOrDefault()),
            ["resolver"] = n =>
            {
                IMapper mapper = null!;
                mapper = With(c => c.CreateMap<FdNode, FdNodeDto>().ForMember(d => d.Next, o => o.MapFrom(s => mapper.Map<FdNode, FdNodeDto>(s.Next!))));
                return Count(mapper.Map<FdNodeDto>(Chain(n)), d => d.Next);
            },
            ["hook"] = n =>
            {
                IMapper mapper = null!;
                mapper = With(c => c.CreateMap<FdNode, FdNodeDto>().ForMember(d => d.Next, o => o.Ignore())
                    .AfterMap((s, d) => d.Next = s.Next is null ? null : mapper.Map<FdNodeDto>(s.Next)));
                return Count(mapper.Map<FdNodeDto>(Chain(n)), d => d.Next);
            },
        };

        private static void Configure(IMapperConfigurationExpression c)
        {
            c.CreateMap<FdNode, FdNodeDto>().ForMember(d => d.Value, o => o.MapFrom(s => s.Value + 1));
            c.CreateMap<FdTree, FdTreeList>().ForMember(d => d.Value, o => o.MapFrom(s => s.Value + 1));
            c.CreateMap<FdTree, FdTreeSet>().ForMember(d => d.Value, o => o.MapFrom(s => s.Value + 1));
            c.CreateMap<FdIndex, FdIndexDto>().ForMember(d => d.Value, o => o.MapFrom(s => s.Value + 1));
        }

        public static IEnumerable<object[]> DoorNames() => Doors.Keys.Select(name => new object[] { name });

        private static Exception? On(int stackBytes, Action work)
        {
            Exception? thrown = null;
            var thread = new Thread(() => thrown = Record.Exception(work), stackBytes);
            thread.Start();
            thread.Join();
            return thrown;
        }

        private static void AssertTooDeep(Exception? thrown) => Assert.StartsWith(
            "[Mapsicle] The graph is too deep for this thread's stack",
            Assert.IsAssignableFrom<InvalidOperationException>(thrown).Message);

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void AGraphTooDeepForTheStackThrowsAndTheThreadStillMaps(string door)
        {
            var after = 0;

            Assert.Null(On(Usual, () =>
            {
                AssertTooDeep(Record.Exception(() => Doors[door](Deep)));
                after = Doors[door](200);
            }));

            Assert.Equal(200, after);
        }

        // One throw went past every level, which took three seconds on .NET 8 for a chain on an 8 MB stack.
        [Theory]
        [MemberData(nameof(DoorNames))]
        public void TheErrorComesOutOfADeepGraphInShortStretches(string door)
        {
            Assert.Null(On(2 * Usual, () =>
            {
                // Deep enough for 8 MB: a thread can be given a finished one's larger stack.
                var (error, all, longest) = ThrowLength.Of(() => Doors[door](4 * Deep));

                AssertTooDeep(error);
                Assert.True(all > 2_000, $"only {all:N0} frames deep");
                Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
            }));
        }

        [Theory]
        [MemberData(nameof(DoorNames))]
        public void AStackThatHoldsTheGraphMapsAllOfIt(string door)
        {
            var length = 0;

            Assert.Null(On(Large, () => length = Doors[door](Deep)));

            Assert.Equal(Deep, length);
        }

        // Neither counts a level, so nothing asked about the stack and the process died.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AConverterOrAFactoryThatMapsDownAChainThrowsInsteadOfOverflowing(bool factory)
        {
            IMapper mapper = null!;
            FdNodeDto Build(FdNode node) =>
                new() { Value = node.Value, Next = node.Next is null ? null : mapper.Map<FdNode, FdNodeDto>(node.Next) };
            mapper = With(c =>
            {
                if (factory) c.CreateMap<FdNode, FdNodeDto>().ConstructUsing(s => Build(s));
                else c.CreateConverter<FdNode, FdNodeDto>(s => Build(s));
            });
            var length = 0;

            AssertTooDeep(On(Usual, () => mapper.Map<FdNode, FdNodeDto>(Chain(Deep))));

            Assert.Null(On(Usual, () => length = Count(mapper.Map<FdNode, FdNodeDto>(Chain(200)), d => d.Next)));
            Assert.Equal(200, length);
        }

        public class FdBadge { public int Value { get; set; } }
        public class FdStep : FdBadge { public FdStep? Next { get; set; } public FdBadge? Self { get; set; } }
        public class FdStepDto { public int Value { get; set; } public FdStepDto? Next { get; set; } public FdBadgeDto? Self { get; set; } }
        public class FdBadgeDto { public string? Via { get; set; } }

        // The README said such a member came back null past MaxDepth.
        [Fact]
        public void AnInstanceAConvertedMemberHoldsAgainIsMappedThroughItsOtherPairPastMaxDepth()
        {
            FdStep? head = null;
            for (var i = 0; i < 200; i++)
            {
                head = new FdStep { Value = i, Next = head };
                head.Self = head;
            }

            var mapper = With(c =>
            {
                c.CreateMap<FdStep, FdStepDto>().ForMember(d => d.Value, o => o.MapFrom(s => s.Value + 1));
                c.CreateConverter<FdBadge, FdBadgeDto>(s => new FdBadgeDto { Via = "converter" });
                c.CreateMap<FdStep, FdBadgeDto>().ConstructUsing(s => new FdBadgeDto { Via = "pair" });
            });

            var steps = 0;
            for (var at = mapper.Map<FdStepDto>(head!); at != null; at = at.Next)
            {
                steps++;
                Assert.Equal("pair", at.Self!.Via);
            }

            Assert.Equal(200, steps);
        }

        // Past MaxDepth the items of a list of objects that cannot reach their own type were lost,
        // and so was an instance a resolver maps into a second type.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatAChainHoldsPastMaxDepthIsMapped(bool ordersConfigured)
        {
            FdStage? head = null;
            for (var i = 0; i < 200; i++)
            {
                head = new FdStage { Next = head, Main = new FdOrder { Id = i, City = new FdCity { Name = "m" } } };
                for (var j = 0; j < 3; j++) head.Orders.Add(new FdOrder { Id = j, City = new FdCity { Name = "c" } });
            }

            IMapper mapper = null!;
            mapper = With(c =>
            {
                c.CreateMap<FdStage, FdStageDto>().ForMember(d => d.Value, o => o.MapFrom(s => 7));
                c.CreateMap<FdCity, FdCityDto>().ForMember(d => d.Name, o => o.MapFrom(s => s.Name + "!"));
                c.CreateMap<FdOrder, FdOrderBrief>();
                c.CreateMap<FdOrder, FdOrderTwice>().ForMember(d => d.Brief, o => o.MapFrom(s => mapper.Map<FdOrder, FdOrderBrief>(s)));
                if (ordersConfigured) c.CreateMap<FdOrder, FdOrderDto>();
            });

            var stages = 0;
            for (var at = mapper.Map<FdStageDto>(head!); at != null; at = at.Next)
            {
                stages++;
                Assert.Equal(new[] { 0, 1, 2 }, at.Orders!.Select(o => o.Id));
                Assert.All(at.Orders!, o => Assert.StartsWith("c", o.City!.Name));
                Assert.Equal("m!", at.Main!.City!.Name);
                Assert.Equal("m!", at.Main.Brief!.City!.Name);
            }

            Assert.Equal(200, stages);
        }
    }
}
