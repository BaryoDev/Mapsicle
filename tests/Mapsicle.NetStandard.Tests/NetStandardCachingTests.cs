using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using Mapsicle.Caching;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Mapsicle.NetStandard.Tests
{
    public class NsCacheBox<T> { public int Id { get; set; } public T Value { get; set; } = default!; }

    /// <summary>
    /// The cache key, built by the netstandard2.0 assembly: the one an app on .NET 6 or 7 loads.
    /// </summary>
    /// <remarks>
    /// That build cannot refer to DateOnly, TimeOnly or the newer BitConverter methods, so it takes
    /// its own path for each. Sources holding a DateOnly or a TimeOnly had stopped being cached
    /// there while the net8.0 build still cached them, and no test loaded that build to see it.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class NetStandardCachingTests
    {
        public NetStandardCachingTests() => Mapper.ClearCache();

        private static NsCacheBox<T> Box<T>(T value) => new NsCacheBox<T> { Id = 1, Value = value };

        private static void AssertServedFromTheCache<T>(Func<T> make)
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var first = Box(make()).MapToCachedAuto<NsCacheBox<T>>(cache);

            Assert.NotNull(first);
            Assert.Same(first, Box(make()).MapToCachedAuto<NsCacheBox<T>>(cache));
        }

        private static void AssertEachGetsItsOwn<T>(T first, T second, Func<T, string> read)
        {
            Assert.NotEqual(read(first), read(second));

            var cache = new MemoryCache(new MemoryCacheOptions());
            Assert.Equal(read(first), read(Box(first).MapToCachedAuto<NsCacheBox<T>>(cache)!.Value));
            Assert.Equal(read(second), read(Box(second).MapToCachedAuto<NsCacheBox<T>>(cache)!.Value));
        }

        [Fact]
        public void TheCachingAssemblyUnderTest_IsTheNetStandardBuild()
        {
            var target = typeof(CachingExtensions).Assembly.GetCustomAttribute<TargetFrameworkAttribute>();

            Assert.NotNull(target);
            Assert.Contains(".NETStandard,Version=v2.0", target!.FrameworkName);
        }

        [Fact]
        public void DateOnlyAndTimeOnly_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new DateOnly(2026, 1, 2));
            AssertServedFromTheCache(() => new TimeOnly(10, 30, 1));
        }

        [Fact]
        public void DateOnlyAndTimeOnly_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(new DateOnly(2026, 1, 2), new DateOnly(2026, 2, 1), v => v.ToString("O"));

            // The default text of a TimeOnly stops at the minute.
            AssertEachGetsItsOwn(new TimeOnly(10, 30, 1), new TimeOnly(10, 30, 2), v => v.ToString("O"));
            AssertEachGetsItsOwn(new TimeOnly(10, 30, 1), new TimeOnly(10, 30, 1).Add(TimeSpan.FromTicks(1)), v => v.ToString("O"));
        }

        [Fact]
        public void NumbersThatDifferOnlyInTheirBits_DoNotShareACacheEntry()
        {
            AssertEachGetsItsOwn(0.0m, new decimal(0, 0, 0, true, 1), v => decimal.IsNegative(v).ToString());
            AssertEachGetsItsOwn(float.NaN, BitConverter.Int32BitsToSingle(0x7FC00001), v => BitConverter.SingleToInt32Bits(v).ToString("x"));
            AssertEachGetsItsOwn(
                double.NaN, BitConverter.Int64BitsToDouble(0x7FF8000000000001), v => BitConverter.DoubleToInt64Bits(v).ToString("x"));
        }

        [Fact]
        public void Control_Numbers_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => 1.5m);
            AssertServedFromTheCache(() => -2.5f);
            AssertServedFromTheCache(() => 1.5);
        }

        [Fact]
        public void GenerateCacheKey_StringsThatDifferInAnUnpairedSurrogate_GetDifferentKeys()
        {
            var keyA = CachingExtensions.GenerateCacheKey(Box("x\uD800"), typeof(NsCacheBox<string>));
            var keyB = CachingExtensions.GenerateCacheKey(Box("x\uD801"), typeof(NsCacheBox<string>));

            Assert.NotEqual(keyA, keyB);
            Assert.Equal(keyA, CachingExtensions.GenerateCacheKey(Box("x\uD800"), typeof(NsCacheBox<string>)));
        }

        [Fact]
        public void GenerateCacheKey_StringsThatDifferInTheHighByteOfACharacter_GetDifferentKeys()
        {
            // This build hashes the two bytes of each character itself.
            var keyA = CachingExtensions.GenerateCacheKey(Box("\u0100"), typeof(NsCacheBox<string>));
            var keyB = CachingExtensions.GenerateCacheKey(Box("\u0200"), typeof(NsCacheBox<string>));

            Assert.NotEqual(keyA, keyB);
        }

        [Fact]
        public void ACollectionThatComparesByReference_IsServedFromTheCache()
        {
            // This build cannot refer to ReferenceEqualityComparer and finds it by name.
            AssertServedFromTheCache(() => new HashSet<Version>(ReferenceEqualityComparer.Instance) { new Version(1, 2) });
            AssertEachGetsItsOwn(
                new HashSet<Version>(ReferenceEqualityComparer.Instance) { new Version(1, 2) },
                new HashSet<Version> { new Version(1, 2) },
                v => v.Contains(new Version(1, 2)).ToString());
        }

        [Fact]
        public void ImmutableCollections_AreServedFromTheCache_AndGetTheirOwnResult()
        {
            // Nor to the immutable collections, which it finds by the name of one of them.
            AssertServedFromTheCache(() => ImmutableList.Create(1, 2));
            AssertServedFromTheCache(() => ImmutableDictionary.Create<string, int>().Add("ann", 1));
            AssertEachGetsItsOwn(ImmutableList.Create(1, 2), ImmutableList.Create(2, 1), v => string.Join(",", v));
            AssertEachGetsItsOwn(
                ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "ann"),
                ImmutableHashSet.Create("ann"),
                v => v.Contains("ANN").ToString());
        }
    }
}
