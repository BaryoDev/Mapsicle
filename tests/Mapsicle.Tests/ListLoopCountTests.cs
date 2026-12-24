using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// The compiled list loop counts its elements together, so these pin that it counts exactly what
    /// counting them one by one did: the smallest limit each call passes with.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class ListLoopCountTests : IDisposable
    {
        public ListLoopCountTests() => Reset();

        public void Dispose() => Reset();

        private static void Reset()
        {
            Mapper.MaxObjectsPerCall = 0;
            Mapper.PreserveReferences = false;
            Mapper.ResetGeneratedRegistrations();
        }

        public class LlcItem { public int Id { get; set; } }
        public class LlcDerivedItem : LlcItem { public int Extra { get; set; } }
        public class LlcItemDto { public int Id { get; set; } }

        public class LlcInner { public int Id { get; set; } }
        public class LlcInnerDto { public int Id { get; set; } }
        public class LlcOuter { public LlcInner? Inner { get; set; } public List<LlcItem>? Items { get; set; } }
        public class LlcOuterDto { public LlcInnerDto? Inner { get; set; } public List<LlcItemDto>? Items { get; set; } }

        public class LlcFailing
        {
            public bool Fails { get; set; }
            public int Id => Fails ? throw new FormatException("this item cannot be read") : 1;
        }

        /// <summary>A getter that maps inside the call and copes with a failure on its own.</summary>
        public class LlcCoping
        {
            public List<LlcFailing> Read { get; set; } = new();
            public int Id
            {
                get
                {
                    try { return Read.MapTo<LlcItemDto>().Count; }
                    catch (FormatException) { return -1; }
                }
            }
        }

        private static List<LlcItem> Items(int count) => Enumerable.Range(1, count).Select(i => new LlcItem { Id = i }).ToList();

        /// <summary>Every higher limit has to pass too: counted together, a list leaves less room for what follows.</summary>
        private static int SmallestLimit(Action map)
        {
            Mapper.MaxObjectsPerCall = 1_000;
            map();
            var smallest = 0;
            for (var limit = 1; limit < 100; limit++)
            {
                Mapper.MaxObjectsPerCall = limit;
                try
                {
                    map();
                    if (smallest == 0) smallest = limit;
                }
                catch (InvalidOperationException stopped)
                {
                    Assert.Contains("MaxObjectsPerCall", stopped.Message);
                    Assert.True(smallest == 0, $"passed with {smallest} and not with {limit}");
                }
            }

            return smallest;
        }

        [Fact]
        public void EachItemCountsOnce() => Assert.Equal(20, SmallestLimit(() => Assert.Equal(20, Items(20).MapTo<LlcItemDto>().Count)));

        [Fact]
        public void ANullAndADerivedItemCountOnceEach()
        {
            var items = Items(5);
            items.Insert(2, null!);
            items.Add(new LlcDerivedItem { Id = 9 });
            Assert.Equal(7, SmallestLimit(() => Assert.Equal(new int?[] { 1, 2, null, 3, 4, 5, 9 }, items.MapTo<LlcItemDto>().Select(i => i?.Id))));
        }

        /// <summary>Two outer objects, two inner ones and five items.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatAnItemHoldsCountsToo(bool preserving)
        {
            Mapper.PreserveReferences = preserving;
            var outers = new List<LlcOuter>
            {
                new() { Inner = new LlcInner(), Items = Items(3) },
                new() { Inner = new LlcInner(), Items = Items(2) },
            };
            Assert.Equal(9, SmallestLimit(() => Assert.Equal(new[] { 3, 2 }, outers.MapTo<LlcOuterDto>().Select(o => o.Items!.Count))));
        }

        /// <summary>
        /// The items after the one that failed were never built, so they do not count. Two outer items,
        /// and in each the first inner one and the one that failed.
        /// </summary>
        [Fact]
        public void ItemsAfterOneThatFailedAreNotCounted()
        {
            LlcCoping Coping() => new()
            {
                Read = Enumerable.Range(0, 30).Select(i => new LlcFailing { Fails = i == 1 }).ToList(),
            };
            var items = new List<LlcCoping> { Coping(), Coping() };
            Assert.Equal(6, SmallestLimit(() => Assert.Equal(new[] { -1, -1 }, items.MapTo<LlcItemDto>().Select(i => i.Id))));
        }

        public class LlcGenerated { public int Id { get; set; } }
        public class LlcGeneratedDto { public int Id { get; set; } }

        /// <summary>What the generator emits for a flat pair. It counts what it builds itself.</summary>
        [Fact]
        public void AnItemAGeneratedMapperBuildsCountsOnce()
        {
            Mapper.RegisterGenerated<LlcGenerated, LlcGeneratedDto>(s => new LlcGeneratedDto { Id = s.Id }, requiresDepthTracking: false);
            var items = Enumerable.Range(1, 8).Select(i => new LlcGenerated { Id = i }).ToList();
            Assert.Equal(8, SmallestLimit(() => Assert.Equal(8, items.MapTo<LlcGeneratedDto>().Count)));
        }

        /// <summary>A second call starts at zero, also after one that failed or reached the limit.</summary>
        [Fact]
        public void ACallThatFailedLeavesNothingBehind()
        {
            var failing = new List<LlcFailing> { new(), new() { Fails = true }, new() };
            Mapper.MaxObjectsPerCall = 4;
            Assert.Throws<FormatException>(() => failing.MapTo<LlcItemDto>());
            Assert.ThrowsAny<InvalidOperationException>(() => Items(5).MapTo<LlcItemDto>());
            Assert.Equal(4, Items(4).MapTo<LlcItemDto>().Count);
        }

        /// <summary>Every item shape maps the same with the limit far away as right at it.</summary>
        [Fact]
        public void TheLimitIsReachedAtTheSameItemWhateverRoomIsLeft()
        {
            Mapper.MaxObjectsPerCall = 10;
            Assert.Equal(10, Items(10).MapTo<LlcItemDto>().Count);
            Assert.ThrowsAny<InvalidOperationException>(() => Items(11).MapTo<LlcItemDto>());
        }
    }
}
