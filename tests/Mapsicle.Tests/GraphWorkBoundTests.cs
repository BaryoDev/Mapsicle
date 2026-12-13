using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;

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
        public enum Door
        {
            CoreUntyped,
            CoreTyped,
            CoreList,
            CoreTypedList,
            FactoryUntyped,
            FactoryList,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        public static IEnumerable<object[]> ListDoors() =>
            new[] { Door.CoreList, Door.CoreTypedList, Door.FactoryList }.Select(door => new object[] { door });

        public class GwNode { public string Name { get; set; } = ""; public List<GwNode> Links { get; set; } = new(); }

        public class GwNodeDto
        {
            public static int Built;
            public GwNodeDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<GwNodeDto> Links { get; set; } = new();
        }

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

        /// <summary>n nodes, each linking to every other one.</summary>
        private static GwNode Complete(int n)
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
        private static GwNode Ladder(int levels)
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

        private static List<GwNodeDto?> Through(Door door, IReadOnlyList<GwNode> roots, int? limit)
        {
            var factory = MapperFactory.Create(limit is int l ? new MapperOptions { MaxObjectsPerCall = l } : null);
            switch (door)
            {
                case Door.CoreUntyped: return roots.Select(root => Mapper.MapTo<GwNodeDto>(root)).ToList();
                case Door.CoreTyped: return roots.Select(root => root.MapTo<GwNode, GwNodeDto>()).ToList();
                case Door.CoreList: return ((IEnumerable)roots.ToList()).MapTo<GwNodeDto>().ToList<GwNodeDto?>();
                case Door.CoreTypedList: return roots.ToList().MapTo<GwNode, GwNodeDto>().ToList<GwNodeDto?>();
                case Door.FactoryUntyped: return roots.Select(root => factory.MapTo<GwNodeDto>(root)).ToList();
                case Door.FactoryList: return factory.MapTo<GwNodeDto>((IEnumerable)roots.ToList()).ToList<GwNodeDto?>();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        /// <summary>Runs with the core's limit set, and the factory's through its options.</summary>
        private static T WithLimit<T>(int? limit, Func<T> map)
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

        [Theory]
        [MemberData(nameof(Doors))]
        public void TwelveNodesThatEachLinkTheOthersStopAtTheLimit(Door door)
        {
            // Over a billion paths. This ran until the process gave out.
            GwNodeDto.Built = 0;

            var thrown = Assert.Throws<InvalidOperationException>(() =>
                WithLimit(20_000, () => Through(door, new[] { Complete(12) }, 20_000)));

            Assert.Contains("MaxObjectsPerCall", thrown.Message);
            Assert.InRange(GwNodeDto.Built, 1, 20_000);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ALadderOfDiamondsWithNoCycleStopsAtTheLimit(Door door)
        {
            // 2^30 paths to the end node, every one of them a new copy, and no repeat on any path.
            GwNodeDto.Built = 0;

            Assert.Throws<InvalidOperationException>(() =>
                WithLimit(20_000, () => Through(door, new[] { Ladder(30) }, 20_000)));

            Assert.InRange(GwNodeDto.Built, 1, 20_000);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void TwelveNodesStopAtTheDefaultLimit(Door door)
        {
            GwNodeDto.Built = 0;

            Assert.Throws<InvalidOperationException>(() => Through(door, new[] { Complete(12) }, null));

            Assert.InRange(GwNodeDto.Built, 1, 1_000_000);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void NineNodesThatEachLinkTheOthersMapAsBeforeUnderTheDefault(Door door)
        {
            // 109,601 simple paths from the first node, each a copy: the same as 2.6.1.
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { Complete(9) }, null)[0];

            Assert.Equal(8, dto!.Links.Count);
            Assert.Equal(109_601, GwNodeDto.Built);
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
        [MemberData(nameof(ListDoors))]
        public void TheLimitCoversEveryItemOfOneList(Door door)
        {
            // Fifty entries for the same twelve nodes: one call, so one limit, not fifty.
            var root = Complete(12);
            GwNodeDto.Built = 0;

            Assert.Throws<InvalidOperationException>(() =>
                WithLimit(20_000, () => Through(door, Enumerable.Repeat(root, 50).ToList(), 20_000)));

            Assert.InRange(GwNodeDto.Built, 1, 20_000);
        }

        [Theory]
        [InlineData(99, false)]
        [InlineData(100, true)]
        public void ItemsThatShareAnOwnerCountEachCopy(int items, bool throws)
        {
            // Each item copies the owner, and the owner copies every other item: n(n + 1) objects.
            var owner = new GwOwner { Name = "o" };
            for (var i = 0; i < items; i++) owner.Items.Add(new GwItem { Name = "i" + i, Owner = owner });
            GwItemDto.Built = 0;
            GwOwnerDto.Built = 0;

            List<GwItemDto>? Map() => WithLimit(10_000, () => owner.Items.MapTo<GwItem, GwItemDto>());

            if (throws)
            {
                Assert.Throws<InvalidOperationException>(() => Map());
                Assert.InRange(GwItemDto.Built + GwOwnerDto.Built, 1, 10_000);
            }
            else
            {
                Assert.Equal(items, Map()!.Count);
                Assert.Equal(items * (items + 1), GwItemDto.Built + GwOwnerDto.Built);
            }
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void EachCallHasALimitOfItsOwn(Door door)
        {
            var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = 120_000 });
            var root = Complete(9);
            GwNodeDto.Built = 0;

            WithLimit(120_000, () =>
            {
                for (var call = 0; call < 3; call++)
                {
                    var dto = door == Door.CoreUntyped ? Mapper.MapTo<GwNodeDto>(root) : factory.MapTo<GwNodeDto>(root);
                    Assert.NotNull(dto);
                }

                return 0;
            });

            Assert.Equal(3 * 109_601, GwNodeDto.Built);
        }

        [Fact]
        public void ALimitBelowOneKeepsTheDefault()
        {
            var saved = Mapper.MaxObjectsPerCall;
            try
            {
                Mapper.MaxObjectsPerCall = 0;
                Assert.Equal(1_000_000, Mapper.MaxObjectsPerCall);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }

            Assert.Equal(1_000_000, new MapperOptions { MaxObjectsPerCall = -5 }.MaxObjectsPerCall);
        }
    }
}
