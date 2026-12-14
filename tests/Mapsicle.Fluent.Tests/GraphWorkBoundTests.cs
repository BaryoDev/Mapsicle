using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Mapsicle.Fluent;
using Xunit;
using static Mapsicle.Fluent.Tests.GraphWorkBoundTests;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// The objects one fluent call builds from a densely linked graph. Each path is a copy, so a
    /// graph can need far more copies than it has objects; the call stops at MaxObjectsPerCall.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class GraphWorkBoundTests
    {
        internal const int NineNodeCopies = 109_601;

        public enum Door
        {
            Untyped,
            Typed,
            Onto,
            List,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        public class FgNode { public string Name { get; set; } = ""; public List<FgNode> Links { get; set; } = new(); }

        public class FgNodeDto
        {
            public static int Built;
            public FgNodeDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<FgNodeDto> Links { get; set; } = new();
        }

        public class FgPair { public FgNode? A { get; set; } public FgNode? B { get; set; } public FgNode? C { get; set; } }

        public class FgPairDto { public FgNodeDto? A { get; set; } public FgNodeDto? B { get; set; } public FgNodeDto? C { get; set; } }

        internal static FgNode Complete(int n)
        {
            var nodes = Enumerable.Range(0, n).Select(i => new FgNode { Name = "n" + i }).ToArray();
            foreach (var from in nodes)
            {
                foreach (var to in nodes)
                {
                    if (from != to) from.Links.Add(to);
                }
            }

            return nodes[0];
        }

        internal static FgNode Ladder(int levels)
        {
            var join = new FgNode { Name = "end" };
            for (var i = levels - 1; i >= 0; i--)
            {
                var a = new FgNode { Name = "a" + i, Links = { join } };
                var b = new FgNode { Name = "b" + i, Links = { join } };
                join = new FgNode { Name = "j" + i, Links = { a, b } };
            }

            return join;
        }

        internal static IMapper NewMapper() => new MapperConfiguration(c =>
        {
            c.CreateMap<FgNode, FgNodeDto>();
            c.CreateMap<FgPair, FgPairDto>();
        }).CreateMapper();

        /// <summary>One call. The onto and list doors take every root, the others the only one.</summary>
        internal static List<FgNodeDto?> Through(Door door, IMapper mapper, params FgNode[] roots)
        {
            switch (door)
            {
                case Door.Untyped: return new List<FgNodeDto?> { mapper.Map<FgNodeDto>(roots.Single()) };
                case Door.Typed: return new List<FgNodeDto?> { mapper.Map<FgNode, FgNodeDto>(roots.Single()) };
                case Door.Onto:
                    var dto = mapper.Map(new FgPair { A = roots[0], B = roots.ElementAtOrDefault(1), C = roots.ElementAtOrDefault(2) }, new FgPairDto());
                    return new[] { dto.A, dto.B, dto.C }.Where(node => node != null).ToList();
                case Door.List: return mapper.Map<List<FgNodeDto>>(roots.ToList())!.ToList<FgNodeDto?>();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        internal static T WithLimit<T>(int limit, Func<T> map)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = limit;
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

        internal static void Stopped(Action map)
        {
            var thrown = Assert.ThrowsAny<InvalidOperationException>(map);
            Assert.Contains("MaxObjectsPerCall", thrown.Message);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void NineNodesMapAsBeforeUnderTheDefault(Door door)
        {
            var mapper = NewMapper();
            FgNodeDto.Built = 0;

            var dto = Through(door, mapper, Complete(9))[0];

            Assert.Equal(8, dto!.Links.Count);
            Assert.Equal(NineNodeCopies, FgNodeDto.Built);
        }

        [Theory]
        [InlineData(Door.Onto)]
        [InlineData(Door.List)]
        public void TheRootsOfOneCallShareOneCount(Door door)
        {
            var mapper = NewMapper();
            var root = Complete(9);
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => Through(door, mapper, root, root, root)));

            BuiltAbout(250_000, 8, FgNodeDto.Built);
        }

        [Fact]
        public void ListsOfListsShareOneCount()
        {
            var mapper = NewMapper();
            var root = Complete(9);
            var groups = new List<List<FgNode>> { new() { root }, new() { root }, new() { root } };
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => mapper.Map<List<List<FgNodeDto>>>(groups)));

            BuiltAbout(250_000, 8, FgNodeDto.Built);
        }

        public struct FgBox { public FgNode? Node { get; set; } }

        public struct FgBoxDto { public FgNodeDto? Node { get; set; } }

        [Theory]
        [InlineData("dictionaries")]
        [InlineData("structs")]
        public void ElementsOfAnyShapeShareOneCount(string shape)
        {
            var mapper = NewMapper();
            var root = Complete(9);
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(250_000, () => shape == "dictionaries"
                ? (object)mapper.Map<List<Dictionary<string, FgNodeDto>>>(new List<Dictionary<string, FgNode>> { new() { ["a"] = root }, new() { ["b"] = root }, new() { ["c"] = root } })!
                : mapper.Map<List<FgBoxDto>>(new List<FgBox> { new() { Node = root }, new() { Node = root }, new() { Node = root } })!));

            BuiltAbout(250_000, 8, FgNodeDto.Built);
        }

        [Fact]
        public void TheLimitIsNotSwallowedByACollectionBuiltFromItsItems()
        {
            var mapper = NewMapper();
            var nodes = new List<FgNode> { Complete(12) };
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => mapper.Map<HashSet<FgNodeDto>>(nodes)));

            BuiltAbout(20_000, 11, FgNodeDto.Built);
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
            var mapper = NewMapper();
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => Through(door, mapper, Complete(12))));

            BuiltAbout(20_000, 11, FgNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void ALadderOfDiamondsWithNoCycleStopsAtTheLimit(Door door)
        {
            var mapper = NewMapper();
            FgNodeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => Through(door, mapper, Ladder(30))));

            // A join costs three, itself and its two links; the nodes under it two.
            BuiltAbout(20_000, 1, FgNodeDto.Built);
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void AStoppedCallLeavesTheNextOneWhole(Door door)
        {
            var mapper = NewMapper();
            var ladder = Ladder(30);
            var lower = ladder;
            for (var level = 0; level < 25; level++) lower = lower.Links[0].Links[0];

            WithLimit(20_000, () =>
            {
                Stopped(() => Through(door, mapper, ladder));

                FgNodeDto.Built = 0;
                var dto = Through(door, mapper, lower)[0];
                Assert.Equal("j25", dto!.Name);
                Assert.Equal(125, FgNodeDto.Built);
                return 0;
            });
        }
    }
}
