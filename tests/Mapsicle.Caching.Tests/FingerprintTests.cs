using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Mapsicle;
using Mapsicle.Caching;
using Mapsicle.Fluent;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace Mapsicle.Caching.Tests
{
    public class FpSrc<T> { public int Id { get; set; } public T Value { get; set; } = default!; }
    public class FpDto<T> { public int Id { get; set; } public T Value { get; set; } = default!; }

    public class FpPlain { public int Id { get; set; } public string Name { get; set; } = ""; }
    public class FpPlainDto { public int Id { get; set; } public string Name { get; set; } = ""; }

    public interface IFpSealed { string Reveal(); }

    // "alice" and "carol" have the same Length, so every public member of the two values is equal.
    public readonly struct FpNote
    {
        private readonly string _text;
        public FpNote(string text) => _text = text;
        public int Length => _text?.Length ?? 0;
        public string Reveal() => _text;
    }

    public class FpVault : IFpSealed
    {
        private readonly string _text;
        public FpVault(string text) => _text = text;
        public int Length => _text.Length;
        public string Reveal() => _text;
    }

    public class FpVaultChild : FpVault
    {
        public FpVaultChild(string text) : base(text) { }
        public int Id { get; set; }
    }

    public class FpTaggedList : List<int>
    {
        private readonly string _tag;
        public FpTaggedList(string tag) => _tag = tag;
        public string Reveal() => _tag;
    }

    public class FpLabelledList : List<int> { public string Label { get; set; } = ""; }

    public class FpManual
    {
        private string _name = "";
        public string Name { get => _name; set => _name = value; }
    }

    public class FpWriteMostly
    {
        public int Id { get; set; }
        public string Text { private get; set; } = "";
        public string Reveal() => Text;
    }

    public class FpGetOnly
    {
        public FpGetOnly(string name) => Name = name;
        public string Name { get; }
        public int Rank { get; init; }
    }

    public class FpRequired { public required int Id { get; set; } }

    public readonly struct FpReadOnly
    {
        public FpReadOnly(int id) => Id = id;
        public int Id { get; }
    }

    // The field keyword: the backing field is named like an auto-property's, the getter is not
    // the compiler's. Levels 5 and 7 both read as 1, and the record's equality tells them apart.
    public record struct FpClamped { public int Level { get => field > 0 ? 1 : 0; set; } }

    public class FpSink { public int X { get => field * 0; set => field = value; } }

    public class FpPassThrough { public int X { get => field; set; } }

    public class FpAbsolute { public int X { get; set => field = Math.Abs(value); } }

    public record FpRecord(int Id, string Name);

    public readonly record struct FpPoint(int X, int Y);

    [StructLayout(LayoutKind.Sequential, Size = 8)]
    public struct FpPadded { public byte First; }

    [InlineArray(2)]
    public struct FpInline { public int First; }

    public class FpAccount
    {
        private readonly string _secret;
        public FpAccount(string secret) => _secret = secret;
        public int Id { get; set; }
        public string Reveal() => _secret;
    }

    public class FpAccountDto { public int Id { get; set; } public string Secret { get; set; } = ""; }

    public class FpStamped
    {
        private string _note = "";
        public int Id { get; set; }
        public void Annotate(string note) => _note = note;
        public string Note() => _note;
    }

    /// <summary>
    /// A cached result may only be returned when the mapper would have read the same values.
    /// </summary>
    /// <remarks>
    /// A source was described by its public properties and fields, so a value that keeps its state
    /// elsewhere described itself the same way whatever it held: a JsonElement shows only ValueKind,
    /// a BigInteger only Sign and four flags. Two sources differing only in such a member shared a
    /// fingerprint, and the second caller was handed the first caller's mapped result.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class FingerprintTests
    {
        public FingerprintTests() => Mapper.ClearCache();

        private static MemoryCache NewCache() => new MemoryCache(new MemoryCacheOptions());

        private static CachedMapper NewCachedMapper() =>
            new CachedMapper(new MapperConfiguration(_ => { }).CreateMapper(), NewCache());

        private static FpSrc<T> Src<T>(T value) => new FpSrc<T> { Id = 1, Value = value };

        private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement;

        /// <summary>
        /// Maps two sources that differ only in <paramref name="first"/> and
        /// <paramref name="second"/> through every door that keys by content, sharing one cache
        /// per door, and checks the second is not answered with the first's result.
        /// </summary>
        private static void AssertEachGetsItsOwn<T>(T first, T second, Func<T, string> read)
        {
            var a = Src(first);
            var b = Src(second);
            var expectedA = read(first);
            var expectedB = read(second);
            Assert.NotEqual(expectedA, expectedB);

            var cache = NewCache();
            Assert.Equal(expectedA, read(a.MapToCachedAuto<FpDto<T>>(cache)!.Value));
            Assert.Equal(expectedB, read(b.MapToCachedAuto<FpDto<T>>(cache)!.Value));

            var untyped = NewCachedMapper();
            Assert.Equal(expectedA, read(untyped.Map<FpDto<T>>(a)!.Value));
            Assert.Equal(expectedB, read(untyped.Map<FpDto<T>>(b)!.Value));

            var typed = NewCachedMapper();
            Assert.Equal(expectedA, read(typed.Map<FpSrc<T>, FpDto<T>>(a)!.Value));
            Assert.Equal(expectedB, read(typed.Map<FpSrc<T>, FpDto<T>>(b)!.Value));
        }

        /// <summary>Two sources built separately with equal content share one cached result.</summary>
        private static void AssertServedFromTheCache<T>(Func<T> make)
        {
            var cache = NewCache();
            var first = Src(make()).MapToCachedAuto<FpDto<T>>(cache);
            Assert.NotNull(first);
            Assert.Same(first, Src(make()).MapToCachedAuto<FpDto<T>>(cache));

            var mapper = NewCachedMapper();
            var viaMapper = mapper.Map<FpDto<T>>(Src(make()));
            Assert.NotNull(viaMapper);
            Assert.Same(viaMapper, mapper.Map<FpDto<T>>(Src(make())));

            Assert.Equal(
                CachingExtensions.GenerateCacheKey(Src(make()), typeof(FpDto<T>)),
                CachingExtensions.GenerateCacheKey(Src(make()), typeof(FpDto<T>)));
        }

        /// <summary>The same source object, mapped twice, is mapped twice and nothing is stored.</summary>
        private static void AssertMappedWithoutTheCache<T>(T value)
        {
            var source = Src(value);

            var cache = NewCache();
            var first = source.MapToCachedAuto<FpDto<T>>(cache);
            Assert.NotNull(first);
            Assert.NotSame(first, source.MapToCachedAuto<FpDto<T>>(cache));
            Assert.Equal(0, cache.Count);

            var mapperCache = NewCache();
            var mapper = new CachedMapper(new MapperConfiguration(_ => { }).CreateMapper(), mapperCache);
            Assert.NotSame(mapper.Map<FpDto<T>>(source), mapper.Map<FpDto<T>>(source));
            Assert.NotSame(mapper.Map<FpSrc<T>, FpDto<T>>(source), mapper.Map<FpSrc<T>, FpDto<T>>(source));
            Assert.Equal(0, mapperCache.Count);

            Assert.Throws<NotSupportedException>(() => CachingExtensions.GenerateCacheKey(source, typeof(FpDto<T>)));
        }

        // ---- The finding: opaque framework values ----------------------------------------------

        [Fact]
        public void TwoDifferentJsonPayloadsDoNotShareACacheEntry()
        {
            var cache = NewCache();
            var a = Src(Json("{\"user\":\"alice\",\"balance\":10}"));
            var b = Src(Json("{\"user\":\"bob\",\"balance\":99}"));

            Assert.Equal("{\"user\":\"alice\",\"balance\":10}", a.MapToCachedAuto<FpDto<JsonElement>>(cache)!.Value.GetRawText());
            Assert.Equal("{\"user\":\"bob\",\"balance\":99}", b.MapToCachedAuto<FpDto<JsonElement>>(cache)!.Value.GetRawText());
        }

        [Fact]
        public void CachedMapper_TwoDifferentJsonPayloadsDoNotShareACacheEntry()
        {
            var a = Src(Json("{\"user\":\"alice\"}"));
            var b = Src(Json("{\"user\":\"bob\"}"));

            var untyped = NewCachedMapper();
            Assert.Equal("{\"user\":\"alice\"}", untyped.Map<FpDto<JsonElement>>(a)!.Value.GetRawText());
            Assert.Equal("{\"user\":\"bob\"}", untyped.Map<FpDto<JsonElement>>(b)!.Value.GetRawText());

            var typed = NewCachedMapper();
            Assert.Equal("{\"user\":\"alice\"}", typed.Map<FpSrc<JsonElement>, FpDto<JsonElement>>(a)!.Value.GetRawText());
            Assert.Equal("{\"user\":\"bob\"}", typed.Map<FpSrc<JsonElement>, FpDto<JsonElement>>(b)!.Value.GetRawText());
        }

        [Fact]
        public void JsonValuesAreMappedWithoutTheCache()
        {
            // A JsonElement belongs to the JsonDocument it was read from, so a cached one would
            // stop working for every later caller when the first caller disposes its document.
            AssertMappedWithoutTheCache(Json("{\"user\":\"alice\"}"));
            AssertMappedWithoutTheCache(JsonDocument.Parse("{\"user\":\"alice\"}"));
            AssertMappedWithoutTheCache(JsonNode.Parse("{\"user\":\"alice\"}")!);
        }

        [Fact]
        public void TwoDifferentJsonNodesDoNotShareACacheEntry() =>
            AssertEachGetsItsOwn(JsonNode.Parse("{\"user\":\"alice\"}")!, JsonNode.Parse("{\"user\":\"bob\"}")!, n => n.ToJsonString());

        [Fact]
        public void TwoDifferentBigIntegersDoNotShareACacheEntry() =>
            AssertEachGetsItsOwn(new BigInteger(3), new BigInteger(5), v => v.ToString());

        // ---- State the public members do not show ----------------------------------------------

        [Fact]
        public void AStructWithAPrivateField_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new FpNote("alice"), new FpNote("carol"), v => v.Reveal());

        [Fact]
        public void AClassWithAPrivateField_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new FpVault("alice"), new FpVault("carol"), v => v.Reveal());

        [Fact]
        public void APrivateFieldInABaseType_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new FpVaultChild("alice"), new FpVaultChild("carol"), v => v.Reveal());

        [Fact]
        public void AnAutoPropertyWithANonPublicGetter_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new FpWriteMostly { Text = "alice" }, new FpWriteMostly { Text = "carol" }, v => v.Reveal());

        [Fact]
        public void ANullableOfAnOpaqueStruct_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn<FpNote?>(new FpNote("alice"), new FpNote("carol"), v => v!.Value.Reveal());

        [Fact]
        public void AnOpaqueValueInAList_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new List<FpNote> { new FpNote("alice") }, new List<FpNote> { new FpNote("carol") }, v => v[0].Reveal());

        [Fact]
        public void AnOpaqueValueInAnArray_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new[] { new FpNote("alice") }, new[] { new FpNote("carol") }, v => v[0].Reveal());

        [Fact]
        public void AnOpaqueDictionaryValue_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(
                new Dictionary<string, FpNote> { ["k"] = new FpNote("alice") },
                new Dictionary<string, FpNote> { ["k"] = new FpNote("carol") },
                v => v["k"].Reveal());

        [Fact]
        public void AnOpaqueDictionaryKey_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(
                new Dictionary<FpNote, int> { [new FpNote("alice")] = 1 },
                new Dictionary<FpNote, int> { [new FpNote("carol")] = 1 },
                v => v.Keys.Single().Reveal());

        [Fact]
        public void AnOpaqueValueTwoLevelsDown_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(
                new FpSrc<FpSrc<FpNote>> { Value = new FpSrc<FpNote> { Value = new FpNote("alice") } },
                new FpSrc<FpSrc<FpNote>> { Value = new FpSrc<FpNote> { Value = new FpNote("carol") } },
                v => v.Value.Value.Reveal());

        [Fact]
        public void AnOpaqueValueBehindAnObjectMember_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn<object>(new FpNote("alice"), new FpNote("carol"), v => ((FpNote)v).Reveal());

        [Fact]
        public void AnOpaqueValueBehindAnInterfaceMember_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn<IFpSealed>(new FpVault("alice"), new FpVault("carol"), v => v.Reveal());

        [Fact]
        public void ACollectionTypeWithAPrivateField_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new FpTaggedList("alice") { 1 }, new FpTaggedList("carol") { 1 }, v => v.Reveal());

        [Fact]
        public void AFrameworkCollectionThatIsNotItsItems_IsNotSharedBetweenSources() =>
            // Enumerating a NameValueCollection yields its keys and never its values.
            AssertEachGetsItsOwn(new NameValueCollection { ["k"] = "alice" }, new NameValueCollection { ["k"] = "bob" }, v => v["k"]!);

        [Fact]
        public void ArraysOfDifferentShapeWithTheSameItems_AreNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(new int[2, 3], new int[3, 2], v => v.GetLength(0) + "x" + v.GetLength(1));

        [Fact]
        public void AnInlineArrayPastItsFirstElement_IsNotSharedBetweenSources()
        {
            var a = new FpInline();
            var b = new FpInline();
            a[1] = 7;
            b[1] = 9;

            AssertEachGetsItsOwn(a, b, v => v[1].ToString());
        }

        [Fact]
        public void ASourceWhoseOwnPrivateStateAResolverReads_IsNotSharedBetweenSources()
        {
            var mapper = new CachedMapper(
                new MapperConfiguration(cfg => cfg.CreateMap<FpAccount, FpAccountDto>()
                    .ForMember(d => d.Secret, opt => opt.MapFrom(s => s.Reveal()))).CreateMapper(),
                NewCache());

            Assert.Equal("alice", mapper.Map<FpAccountDto>(new FpAccount("alice") { Id = 1 })!.Secret);
            Assert.Equal("carol", mapper.Map<FpAccountDto>(new FpAccount("carol") { Id = 1 })!.Secret);
        }

        [Fact]
        public void APropertyOverAHandWrittenField_IsMappedWithoutTheCache() =>
            // Nothing short of reading the getter's body proves it returns the field, so this
            // shape gives up the cache rather than be trusted.
            AssertMappedWithoutTheCache(new FpManual { Name = "alice" });

        [Fact]
        public void AGetterWrittenByHandOverTheFieldKeyword_IsNotSharedBetweenSources()
        {
            var a = Src(new FpClamped { Level = 5 });
            var b = Src(new FpClamped { Level = 7 });
            Assert.Equal(a.Value.Level, b.Value.Level);
            Assert.NotEqual(a.Value, b.Value);

            var cache = NewCache();
            Assert.Equal(a.Value, a.MapToCachedAuto<FpDto<FpClamped>>(cache)!.Value);
            Assert.Equal(b.Value, b.MapToCachedAuto<FpDto<FpClamped>>(cache)!.Value);

            var untyped = NewCachedMapper();
            Assert.Equal(a.Value, untyped.Map<FpDto<FpClamped>>(a)!.Value);
            Assert.Equal(b.Value, untyped.Map<FpDto<FpClamped>>(b)!.Value);

            var typed = NewCachedMapper();
            Assert.Equal(a.Value, typed.Map<FpSrc<FpClamped>, FpDto<FpClamped>>(a)!.Value);
            Assert.Equal(b.Value, typed.Map<FpSrc<FpClamped>, FpDto<FpClamped>>(b)!.Value);
        }

        [Fact]
        public void AGetterWrittenByHandOverTheFieldKeyword_IsMappedWithoutTheCache()
        {
            AssertMappedWithoutTheCache(new FpClamped { Level = 5 });
            AssertMappedWithoutTheCache(new FpSink { X = 5 });

            // Returns the field as it is, but only the getter's body says so.
            AssertMappedWithoutTheCache(new FpPassThrough { X = 5 });
        }

        [Fact]
        public void Control_AHandWrittenSetterUnderTheCompilersGetter_IsStillServedFromTheCache()
        {
            AssertServedFromTheCache(() => new FpAbsolute { X = -5 });
            AssertEachGetsItsOwn(new FpAbsolute { X = 5 }, new FpAbsolute { X = 7 }, v => v.X.ToString());
        }

        [Fact]
        public void AStructLargerThanItsFields_IsMappedWithoutTheCache() =>
            AssertMappedWithoutTheCache(new FpPadded { First = 1 });

        [Fact]
        public void ADelegate_IsMappedWithoutTheCache() =>
            AssertMappedWithoutTheCache<Func<string>>(() => "alice");

        [Fact]
        public void AStream_IsMappedWithoutTheCache() =>
            AssertMappedWithoutTheCache<Stream>(new MemoryStream(new byte[] { 1 }));

        [Fact]
        public void ALazySequence_IsMappedWithoutTheCache() =>
            // What a query will yield is in its private fields: the source and the predicate.
            AssertMappedWithoutTheCache<IEnumerable<int>>(new[] { 1, 2, 3 }.Where(i => i > 1));

        // ---- Controls: what must still be served from the cache ---------------------------------

        [Fact]
        public void Control_APlainDto_IsStillServedFromTheCache()
        {
            var cache = NewCache();
            var first = new FpPlain { Id = 1, Name = "ann" }.MapToCachedAuto<FpPlainDto>(cache);
            var second = new FpPlain { Id = 1, Name = "ann" }.MapToCachedAuto<FpPlainDto>(cache);
            var other = new FpPlain { Id = 1, Name = "bea" }.MapToCachedAuto<FpPlainDto>(cache);

            Assert.Equal("ann", first!.Name);
            Assert.Same(first, second);
            Assert.Equal("bea", other!.Name);
            Assert.Equal(2, cache.Count);
        }

        [Fact]
        public void Control_CachedMapper_APlainDto_IsStillServedFromTheCache()
        {
            var cache = NewCache();
            var mapper = new CachedMapper(new MapperConfiguration(_ => { }).CreateMapper(), cache);

            var first = mapper.Map<FpPlainDto>(new FpPlain { Id = 1, Name = "ann" });
            var second = mapper.Map<FpPlainDto>(new FpPlain { Id = 1, Name = "ann" });
            var typed = mapper.Map<FpPlain, FpPlainDto>(new FpPlain { Id = 1, Name = "ann" });
            var typedAgain = mapper.Map<FpPlain, FpPlainDto>(new FpPlain { Id = 1, Name = "ann" });

            Assert.Equal("ann", first!.Name);
            Assert.Same(first, second);
            Assert.Same(typed, typedAgain);
            Assert.Equal(2, cache.Count);
        }

        [Fact]
        public void Control_ShapesWhosePublicMembersAreTheirWholeState_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new FpPlain { Id = 1, Name = "ann" });
            AssertServedFromTheCache(() => new FpRequired { Id = 1 });
            AssertServedFromTheCache(() => new FpReadOnly(1));
            AssertServedFromTheCache(() => new FpRecord(1, "ann"));
            AssertServedFromTheCache(() => new FpPoint(1, 2));
            AssertServedFromTheCache(() => new FpGetOnly("ann") { Rank = 2 });
            AssertServedFromTheCache<object>(() => new { Name = "ann", Rank = 2 });
            AssertServedFromTheCache(() => (1, "ann"));
            AssertServedFromTheCache(() => Tuple.Create(1, "ann"));
            AssertServedFromTheCache(() => new KeyValuePair<string, int>("ann", 1));
            AssertServedFromTheCache(() => DayOfWeek.Friday);
            AssertServedFromTheCache<int?>(() => 5);
            AssertServedFromTheCache<FpNote?>(() => null);
            AssertServedFromTheCache(() => new FpSrc<FpSrc<FpRecord>> { Value = new FpSrc<FpRecord> { Value = new FpRecord(1, "ann") } });
        }

        [Fact]
        public void Control_ShapesWhosePublicMembersAreTheirWholeState_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(new FpRequired { Id = 1 }, new FpRequired { Id = 2 }, v => v.Id.ToString());
            AssertEachGetsItsOwn(new FpReadOnly(1), new FpReadOnly(2), v => v.Id.ToString());
            AssertEachGetsItsOwn(new FpRecord(1, "ann"), new FpRecord(1, "bea"), v => v.Name);
            AssertEachGetsItsOwn(new FpPoint(1, 2), new FpPoint(1, 3), v => v.Y.ToString());
            AssertEachGetsItsOwn(new FpGetOnly("ann") { Rank = 2 }, new FpGetOnly("ann") { Rank = 3 }, v => v.Rank.ToString());
            AssertEachGetsItsOwn<object>(new { Name = "ann" }, new { Name = "bea" }, v => v.ToString()!);
            AssertEachGetsItsOwn((1, "ann"), (1, "bea"), v => v.Item2);
            AssertEachGetsItsOwn(Tuple.Create(1, "ann"), Tuple.Create(1, "bea"), v => v.Item2);
            AssertEachGetsItsOwn(DayOfWeek.Monday, DayOfWeek.Friday, v => v.ToString());
        }

        [Fact]
        public void Control_FrameworkCollections_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new List<FpRecord> { new FpRecord(1, "ann") });
            AssertServedFromTheCache(() => new[] { 1, 2, 3 });
            AssertServedFromTheCache(() => new Dictionary<string, int> { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Hashtable { ["ann"] = 1 });
            AssertServedFromTheCache(() => new FpLabelledList { 1, 2 });
        }

        [Fact]
        public void Control_FrameworkCollections_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(new List<FpRecord> { new FpRecord(1, "ann") }, new List<FpRecord> { new FpRecord(1, "bea") }, v => v[0].Name);
            AssertEachGetsItsOwn(new Dictionary<string, int> { ["ann"] = 1 }, new Dictionary<string, int> { ["ann"] = 2 }, v => v["ann"].ToString());
            AssertEachGetsItsOwn(new Dictionary<string, int> { ["ann"] = 1 }, new Dictionary<string, int> { ["bea"] = 1 }, v => v.Keys.Single());
            AssertEachGetsItsOwn(new Hashtable { ["ann"] = 1 }, new Hashtable { ["ann"] = 2 }, v => v["ann"]!.ToString()!);
            AssertEachGetsItsOwn(new FpLabelledList { Label = "ann" }, new FpLabelledList { Label = "bea" }, v => v.Label);
        }

        [Fact]
        public void Control_AnAnonymousSource_IsServedFromTheCache()
        {
            var cache = NewCache();
            var first = new { Id = 1, Name = "ann" }.MapToCachedAuto<FpPlainDto>(cache);
            var second = new { Id = 1, Name = "ann" }.MapToCachedAuto<FpPlainDto>(cache);
            var other = new { Id = 1, Name = "bea" }.MapToCachedAuto<FpPlainDto>(cache);

            Assert.Equal("ann", first!.Name);
            Assert.Same(first, second);
            Assert.Equal("bea", other!.Name);
        }

        // ---- Framework values described by an exact text ---------------------------------------

        [Fact]
        public void FrameworkValuesWithAnExactText_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => BigInteger.Parse("123456789012345678901234567890"));
            AssertServedFromTheCache(() => new Complex(1.5, -2.5));
            AssertServedFromTheCache(() => new Version(1, 2, 3));
            AssertServedFromTheCache(() => new Uri("https://example.com/a?b=c"));
            AssertServedFromTheCache(() => new Uri("/a?b=c", UriKind.Relative));
            AssertServedFromTheCache(() => IPAddress.Parse("10.0.0.1"));
            AssertServedFromTheCache(() => IPAddress.Loopback);
            AssertServedFromTheCache(() => (Half)1.5);
            AssertServedFromTheCache(() => Int128.MaxValue);
            AssertServedFromTheCache(() => UInt128.MaxValue);
            AssertServedFromTheCache(() => new DateOnly(2026, 1, 2));
            AssertServedFromTheCache(() => new TimeOnly(10, 30, 1));
        }

        [Fact]
        public void FrameworkValuesWithAnExactText_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(BigInteger.Parse("123456789012345678901234567890"), BigInteger.Parse("123456789012345678901234567891"), v => v.ToString());
            AssertEachGetsItsOwn(new Complex(1, 2), new Complex(1, 3), v => v.Imaginary.ToString());
            AssertEachGetsItsOwn(new Version(1, 2), new Version(1, 2, 0), v => v.ToString());
            AssertEachGetsItsOwn(new Uri("https://example.com/a"), new Uri("https://example.com/b"), v => v.OriginalString);
            AssertEachGetsItsOwn(new Uri("http://example.com/a b"), new Uri("http://example.com/a%20b"), v => v.OriginalString);
            AssertEachGetsItsOwn(new Uri("/a", UriKind.Relative), new Uri("/b", UriKind.Relative), v => v.OriginalString);
            AssertEachGetsItsOwn(IPAddress.Parse("10.0.0.1"), IPAddress.Parse("10.0.0.2"), v => v.ToString());
            AssertEachGetsItsOwn(IPAddress.Parse("fe80::1%3"), IPAddress.Parse("fe80::1%4"), v => v.ToString());
            AssertEachGetsItsOwn((Half)1.5, (Half)2.5, v => v.ToString());
            AssertEachGetsItsOwn(Int128.MaxValue, Int128.MaxValue - 1, v => v.ToString());
            AssertEachGetsItsOwn(UInt128.MaxValue, UInt128.MaxValue - 1, v => v.ToString());
            AssertEachGetsItsOwn(new DateOnly(2026, 1, 2), new DateOnly(2026, 2, 1), v => v.ToString("O"));
            AssertEachGetsItsOwn(new TimeOnly(10, 30, 1), new TimeOnly(10, 30, 2), v => v.ToString("O"));
            AssertEachGetsItsOwn(new TimeOnly(10, 30, 1), new TimeOnly(10, 30, 1).Add(TimeSpan.FromTicks(1)), v => v.ToString("O"));
        }

        // ---- The distributed lane uses the same description to prove a value round trips --------

        [Fact]
        public async Task MapToCachedAsync_ADestinationWithStateJsonDoesNotCarry_IsNotStored()
        {
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
            var stamped = new FpStamped { Id = 1 };
            stamped.Annotate("alice");
            var source = Src(stamped);

            var first = await source.MapToCachedAsync<FpDto<FpStamped>>(cache, "fp-stamped");
            var second = await source.MapToCachedAsync<FpDto<FpStamped>>(cache, "fp-stamped");

            Assert.Equal("alice", first!.Value.Note());
            Assert.Equal("alice", second!.Value.Note());
            Assert.Null(await cache.GetAsync("fp-stamped"));
        }

        [Fact]
        public async Task Control_MapToCachedAsync_APlainDto_IsStillStored()
        {
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

            await new FpPlain { Id = 1, Name = "stored" }.MapToCachedAsync<FpPlainDto>(cache, "fp-plain");
            var hit = await new FpPlain { Id = 1, Name = "fresh" }.MapToCachedAsync<FpPlainDto>(cache, "fp-plain");

            Assert.Equal("stored", hit!.Name);
        }
    }
}
