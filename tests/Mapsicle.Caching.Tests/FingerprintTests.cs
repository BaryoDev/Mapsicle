using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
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

    public class FpComparerDictionary : Dictionary<string, int>
    {
        public FpComparerDictionary(IEqualityComparer<string> comparer) : base(comparer) { }
    }

    public class FpLengthComparer : EqualityComparer<string>
    {
        public override bool Equals(string? x, string? y) => x?.Length == y?.Length;
        public override int GetHashCode(string obj) => obj.Length;
    }

    public class FpOrders : Collection<int> { }

    public class FpNamedList : List<int>
    {
        public FpNamedList(string name) : base(new[] { 1, 2 }) => Name = name;
        public string Name { get; set; }
    }

    public class FpNamedCollection : Collection<int>
    {
        public FpNamedCollection(string name) : base(new List<int> { 1, 2 }) => Name = name;
        public string Name { get; set; }
    }

    public class FpMaskedList : List<string>, IEnumerable<string>, IEnumerable
    {
        public static int Reads;

        public new IEnumerator<string> GetEnumerator()
        {
            Reads++;
            var shown = new List<string>();
            for (var i = 0; i < Count; i++)
            {
                if (!this[i].StartsWith("secret:", StringComparison.Ordinal)) shown.Add(this[i]);
            }

            return shown.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class FpMaskedDictionary : Dictionary<string, string>, IEnumerable<KeyValuePair<string, string>>, IEnumerable
    {
        public new IEnumerator<KeyValuePair<string, string>> GetEnumerator()
        {
            var shown = new List<KeyValuePair<string, string>>();
            foreach (var key in Keys)
            {
                if (key != "password") shown.Add(new KeyValuePair<string, string>(key, this[key]));
            }

            return shown.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class FpMaskedArrayList : ArrayList
    {
        public override IEnumerator GetEnumerator() => ToArray().Take(Count - 1).GetEnumerator();
    }

    public class FpShortArrayList : ArrayList
    {
        public override int Count => base.Count - 1;
    }

    public class FpMaskedQueue : Queue
    {
        public FpMaskedQueue(params object[] items)
        {
            foreach (var item in items) Enqueue(item);
        }

        public override IEnumerator GetEnumerator() => ToArray().Take(Count - 1).GetEnumerator();
    }

    public class FpMaskedStack : Stack
    {
        public FpMaskedStack(params object[] items)
        {
            foreach (var item in items) Push(item);
        }

        public override IEnumerator GetEnumerator() => ToArray().Take(Count - 1).GetEnumerator();
    }

    public class FpQuietHashtable : Hashtable
    {
        public override IDictionaryEnumerator GetEnumerator() => new Hashtable().GetEnumerator();
    }

    public class FpPrintedList : List<int>
    {
        public override string ToString() => "printed";
    }

    public class FpCheckedCollection : Collection<int>
    {
        protected override void InsertItem(int index, int item) => base.InsertItem(index, item);
    }

    public class FpCiKey : IEquatable<FpCiKey>
    {
        public string Name { get; set; } = "";
        public bool Equals(FpCiKey? other) => string.Equals(Name, other?.Name, StringComparison.OrdinalIgnoreCase);
        public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);
    }

    public record FpMark(int X);

    public class FpCountedSequence : IEnumerable<int>
    {
        public static int Reads;
        public string Name { get; set; } = "";

        public IEnumerator<int> GetEnumerator()
        {
            Reads++;
            return new List<int> { 1, 2 }.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class FpWrappingCollection : Collection<int>
    {
        public FpWrappingCollection(IList<int> inner) : base(inner) { }
        public string Reveal() => ((FpTaggedList)Items).Reveal();
    }

    public class FpReadOnlyView : ReadOnlyCollection<int>
    {
        public FpReadOnlyView(IList<int> inner) : base(inner) { }
        public string Reveal() => ((FpTaggedList)Items).Reveal();
    }

    public class FpUser { public int Id { get; set; } public HashSet<string> Roles { get; set; } = new HashSet<string>(); }
    public class FpUserDto { public int Id { get; set; } public bool IsAdmin { get; set; } }

    public class FpTaggedAddress : IPAddress
    {
        private readonly string _tag;
        public FpTaggedAddress(string tag) : base(new byte[] { 10, 0, 0, 1 }) => _tag = tag;
        public string Reveal() => _tag;
    }

    public enum FpSign { Negative = -1, Positive = 1 }

    public enum FpWide : ulong { Next = ulong.MaxValue - 1, Top = ulong.MaxValue }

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

        // ---- Collections: what the items do not show ---------------------------------------------

        private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;

        [Fact]
        public void ADictionaryWithAnotherComparer_IsNotSharedBetweenSources()
        {
            // The destination is handed the source's dictionary, and a lookup answers by its comparer.
            AssertEachGetsItsOwn(
                new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 },
                new Dictionary<string, int> { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 },
                new Dictionary<string, int>(StringComparer.Ordinal) { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                new Dictionary<string, int>(StringComparer.InvariantCultureIgnoreCase) { ["ann"] = 1 },
                new Dictionary<string, int>(StringComparer.InvariantCulture) { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                new FpComparerDictionary(IgnoreCase) { ["ann"] = 1 },
                new FpComparerDictionary(StringComparer.Ordinal) { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
        }

        [Fact]
        public void ASetOrSortedCollectionWithAnotherComparer_IsNotSharedBetweenSources()
        {
            AssertEachGetsItsOwn(new HashSet<string>(IgnoreCase) { "ann" }, new HashSet<string> { "ann" }, v => v.Contains("ANN").ToString());
            AssertEachGetsItsOwn(
                new SortedSet<string>(IgnoreCase) { "ann" },
                new SortedSet<string>(StringComparer.Ordinal) { "ann" },
                v => v.Contains("ANN").ToString());
            AssertEachGetsItsOwn(
                new SortedDictionary<string, int>(IgnoreCase) { ["ann"] = 1 },
                new SortedDictionary<string, int>(StringComparer.Ordinal) { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                new SortedList<string, int>(IgnoreCase) { ["ann"] = 1 },
                new SortedList<string, int>(StringComparer.Ordinal) { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                new ConcurrentDictionary<string, int>(IgnoreCase) { ["ann"] = 1 },
                new ConcurrentDictionary<string, int> { ["ann"] = 1 },
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(new Hashtable(IgnoreCase) { ["ann"] = 1 }, new Hashtable { ["ann"] = 1 }, v => v.ContainsKey("ANN").ToString());
        }

        [Fact]
        public void ASortedSetWithTheDefaultComparer_IsNotSharedWithAnOrdinalOne()
        {
            // The default comparer for strings follows the culture and Ordinal does not, so the
            // two sort differently once the set holds more than this.
            AssertEachGetsItsOwn(
                new SortedSet<string> { "ann" },
                new SortedSet<string>(StringComparer.Ordinal) { "ann" },
                v => ReferenceEquals(v.Comparer, StringComparer.Ordinal).ToString());
        }

        [Fact]
        public void ACollectionTypeWithAPublicMemberOfItsOwn_IsKeyedByThatMemberToo()
        {
            AssertEachGetsItsOwn(new FpNamedList("alice"), new FpNamedList("carol"), v => v.Name);
            AssertEachGetsItsOwn(new FpNamedCollection("alice"), new FpNamedCollection("carol"), v => v.Name);
            AssertEachGetsItsOwn(new FpNamedList("alice") { 3 }, new FpNamedList("alice") { 4 }, v => string.Join(",", v));
            AssertEachGetsItsOwn(new FpNamedCollection("alice") { 3 }, new FpNamedCollection("alice") { 4 }, v => string.Join(",", v));
            AssertServedFromTheCache(() => new FpNamedList("alice"));
            AssertServedFromTheCache(() => new FpNamedCollection("alice"));
        }

        [Fact]
        public void ASequenceTypeOfTheCallersOwn_IsKeyedByItsMembersAndNeverRead()
        {
            // The mapper copies it by reference and does not read it. The key used to be built by
            // reading it, which a sequence that takes items out, or never ends, does not survive.
            FpCountedSequence.Reads = 0;

            AssertEachGetsItsOwn(new FpCountedSequence { Name = "alice" }, new FpCountedSequence { Name = "carol" }, v => v.Name);
            AssertServedFromTheCache(() => new FpCountedSequence { Name = "alice" });

            Assert.Equal(0, FpCountedSequence.Reads);
        }

        [Fact]
        public void ACollectionSubclassWithAnEnumeratorOfItsOwn_IsNotSharedBetweenSources()
        {
            // The destination is handed the list itself, where the indexer shows every item. The
            // key was built from what the subclass's enumerator yields.
            FpMaskedList.Reads = 0;

            AssertEachGetsItsOwn(new FpMaskedList { "a", "secret:alice" }, new FpMaskedList { "a", "secret:carol" }, v => v[1]);
            AssertEachGetsItsOwn(
                new FpMaskedDictionary { ["user"] = "a", ["password"] = "alice" },
                new FpMaskedDictionary { ["user"] = "a", ["password"] = "carol" },
                v => v["password"]);
            AssertEachGetsItsOwn(
                new Collection<string>(new FpMaskedList { "a", "secret:alice" }),
                new Collection<string>(new FpMaskedList { "a", "secret:carol" }),
                v => v[1]);

            Assert.Equal(0, FpMaskedList.Reads);
        }

        [Fact]
        public void ANonGenericCollectionSubclassThatOverridesHowItIsRead_IsNotSharedBetweenSources()
        {
            AssertEachGetsItsOwn(new FpMaskedArrayList { "a", "alice" }, new FpMaskedArrayList { "a", "carol" }, v => v[1]!.ToString()!);
            AssertEachGetsItsOwn(new FpMaskedQueue("a", "alice"), new FpMaskedQueue("a", "carol"), v => v.ToArray()[1]!.ToString()!);
            AssertEachGetsItsOwn(new FpMaskedStack("alice", "a"), new FpMaskedStack("carol", "a"), v => v.ToArray()[1]!.ToString()!);

            // The framework's own enumerator asks an ArrayList subclass for its Count.
            AssertEachGetsItsOwn(new FpShortArrayList { "a", "alice" }, new FpShortArrayList { "a", "carol" }, v => v.ToArray()[1]!.ToString()!);
        }

        [Fact]
        public void AHashtableSubclassThatOverridesAMemberOfIt_IsMappedWithoutTheCache()
        {
            AssertMappedWithoutTheCache(new FpQuietHashtable { ["ann"] = 1 });
        }

        [Fact]
        public void Control_ACollectionSubclassThatLeavesReadingAlone_IsServedFromTheCache()
        {
            AssertServedFromTheCache(() => new FpPrintedList { 1, 2 });
            AssertEachGetsItsOwn(new FpPrintedList { 1 }, new FpPrintedList { 2 }, v => v[0].ToString());

            // A Collection<T> is described by the list it wraps and is not enumerated, so what a
            // subclass overrides does not matter.
            AssertServedFromTheCache(() => new FpCheckedCollection { 1, 2 });
            AssertEachGetsItsOwn(new FpCheckedCollection { 1 }, new FpCheckedCollection { 2 }, v => v[0].ToString());
        }

        [Fact]
        public void ACollectionGivenTheDefaultComparerOfAnotherType_IsNotSharedBetweenSources()
        {
            // EqualityComparer<object>.Default compares by Equals(object), the set's own default
            // by IEquatable<T>, and both were written as "the default".
            AssertEachGetsItsOwn(
                new HashSet<FpCiKey>(EqualityComparer<object>.Default) { new FpCiKey { Name = "ann" } },
                new HashSet<FpCiKey> { new FpCiKey { Name = "ann" } },
                v => v.Contains(new FpCiKey { Name = "ANN" }).ToString());
        }

        [Fact]
        public void ADictionaryThatComparesByCulture_IsNotSharedWithAnOrdinalOne()
        {
            // One character, and the same letter as an e followed by a combining accent.
            AssertEachGetsItsOwn(
                new Dictionary<string, int>(StringComparer.InvariantCulture) { ["\u00E9"] = 1 },
                new Dictionary<string, int>(StringComparer.Ordinal) { ["\u00E9"] = 1 },
                v => v.ContainsKey("e\u0301").ToString());
            AssertEachGetsItsOwn(
                new Dictionary<string, int>(StringComparer.InvariantCultureIgnoreCase) { ["\u00E9"] = 1 },
                new Dictionary<string, int>(IgnoreCase) { ["\u00E9"] = 1 },
                v => v.ContainsKey("E\u0301").ToString());
        }

        [Fact]
        public void Control_ACollectionThatComparesByReference_IsServedFromTheCache()
        {
            // What EF Core gives a collection navigation it creates. Unnamed, an entity loaded
            // with one had stopped being cached.
            AssertServedFromTheCache(() => new HashSet<FpMark>(ReferenceEqualityComparer.Instance) { new FpMark(1) });
            AssertServedFromTheCache(() => new Dictionary<FpMark, int>(ReferenceEqualityComparer.Instance) { [new FpMark(1)] = 1 });
            AssertEachGetsItsOwn(
                new HashSet<FpMark>(ReferenceEqualityComparer.Instance) { new FpMark(1) },
                new HashSet<FpMark>(ReferenceEqualityComparer.Instance) { new FpMark(2) },
                v => v.Single().X.ToString());
        }

        [Fact]
        public void ASetThatComparesByReference_IsNotSharedWithOneThatComparesByValue()
        {
            AssertEachGetsItsOwn(
                new HashSet<FpMark>(ReferenceEqualityComparer.Instance) { new FpMark(1) },
                new HashSet<FpMark> { new FpMark(1) },
                v => v.Contains(new FpMark(1)).ToString());
        }

        [Fact]
        public void TheKeysAndValuesOfADictionary_AreKeyedWithoutTheOtherHalf()
        {
            // Each was described as the whole dictionary, so the keys were not cached when a
            // value hid its state, and keying them wrote every value.
            AssertServedFromTheCache<IEnumerable<string>>(() => new Dictionary<string, FpVault> { ["ann"] = new FpVault("alice") }.Keys);
            AssertServedFromTheCache<IEnumerable<int>>(() => new Dictionary<FpVault, int> { [new FpVault("alice")] = 1 }.Values);

            AssertEachGetsItsOwn<ICollection<string>>(
                new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 }.Keys,
                new Dictionary<string, int>(StringComparer.Ordinal) { ["ann"] = 1 }.Keys,
                v => v.Contains("ANN").ToString());
            AssertMappedWithoutTheCache<IEnumerable<string>>(new Dictionary<string, int>(new FpLengthComparer()) { ["ann"] = 1 }.Keys);
        }

        [Fact]
        public void AnImmutableCollectionWithAnotherComparer_IsNotSharedBetweenSources()
        {
            AssertEachGetsItsOwn(
                ImmutableDictionary.Create<string, int>(IgnoreCase).Add("ann", 1),
                ImmutableDictionary.Create<string, int>().Add("ann", 1),
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                ImmutableDictionary.Create<string, string>(null, IgnoreCase).Add("k", "ann"),
                ImmutableDictionary.Create<string, string>().Add("k", "ann"),
                v => v.Contains(new KeyValuePair<string, string>("k", "ANN")).ToString());
            AssertEachGetsItsOwn(ImmutableHashSet.Create<string>(IgnoreCase, "ann"), ImmutableHashSet.Create("ann"), v => v.Contains("ANN").ToString());
            AssertEachGetsItsOwn(
                ImmutableSortedSet.Create<string>(IgnoreCase, "ann"),
                ImmutableSortedSet.Create<string>(StringComparer.Ordinal, "ann"),
                v => v.Contains("ANN").ToString());
            AssertEachGetsItsOwn(
                ImmutableSortedDictionary.Create<string, int>(IgnoreCase).Add("ann", 1),
                ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal).Add("ann", 1),
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn(
                ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal, IgnoreCase).Add("k", "ann"),
                ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal).Add("k", "ann"),
                v => v.Contains(new KeyValuePair<string, string>("k", "ANN")).ToString());
        }

        [Fact]
        public void AResolverThatAsksASetByItsComparer_GetsEachSourcesOwnAnswer()
        {
            var mapper = new CachedMapper(
                new MapperConfiguration(cfg => cfg.CreateMap<FpUser, FpUserDto>()
                    .ForMember(d => d.IsAdmin, opt => opt.MapFrom(s => s.Roles.Contains("admin")))).CreateMapper(),
                NewCache());

            Assert.True(mapper.Map<FpUserDto>(new FpUser { Id = 1, Roles = new HashSet<string>(IgnoreCase) { "Admin" } })!.IsAdmin);
            Assert.False(mapper.Map<FpUserDto>(new FpUser { Id = 1, Roles = new HashSet<string> { "Admin" } })!.IsAdmin);
        }

        [Fact]
        public void ACollectionWithAComparerOfItsOwn_IsMappedWithoutTheCache()
        {
            // Two comparers of one type can still compare differently, and only they know how.
            AssertMappedWithoutTheCache(new Dictionary<string, int>(StringComparer.Create(CultureInfo.InvariantCulture, true)) { ["ann"] = 1 });
            AssertMappedWithoutTheCache(new HashSet<string>(new FpLengthComparer()) { "ann" });
            AssertMappedWithoutTheCache(new SortedSet<string>(Comparer<string>.Create(string.CompareOrdinal)) { "ann" });
            AssertMappedWithoutTheCache(ImmutableHashSet.Create<string>(new FpLengthComparer(), "ann"));
#pragma warning disable CS0618 // The pair of comparers a Hashtable took before it took one.
            AssertMappedWithoutTheCache(new Hashtable(null, new CaseInsensitiveComparer()) { ["ann"] = 1 });
#pragma warning restore CS0618
        }

        [Fact]
        public void Control_CollectionsWithAFrameworkComparer_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new Dictionary<string, int> { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Dictionary<int, string> { [1] = "ann" });
            AssertServedFromTheCache(() => new Dictionary<DayOfWeek, int> { [DayOfWeek.Friday] = 1 });
            AssertServedFromTheCache(() => new Dictionary<string, object> { ["n"] = 1, ["s"] = "x", ["l"] = new List<int> { 1 } });
            AssertServedFromTheCache(() => new Dictionary<string, int>(StringComparer.Ordinal) { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Dictionary<string, int>(StringComparer.InvariantCulture) { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Dictionary<string, int>(StringComparer.InvariantCultureIgnoreCase) { ["ann"] = 1 });
            AssertServedFromTheCache(() => new FpComparerDictionary(IgnoreCase) { ["ann"] = 1 });
            AssertServedFromTheCache(() => new HashSet<string> { "ann" });
            AssertServedFromTheCache(() => new HashSet<string>(IgnoreCase) { "ann" });
            AssertServedFromTheCache(() => new SortedSet<int> { 1, 2 });
            AssertServedFromTheCache(() => new SortedDictionary<int, string> { [1] = "ann" });
            AssertServedFromTheCache(() => new SortedList<int, string> { [1] = "ann" });
            AssertServedFromTheCache(() => new ConcurrentDictionary<string, int> { ["ann"] = 1 });
            AssertServedFromTheCache(() => new Hashtable(IgnoreCase) { ["ann"] = 1 });
            AssertServedFromTheCache(() => ImmutableDictionary.Create<string, int>().Add("ann", 1));
            AssertServedFromTheCache(() => ImmutableHashSet.Create("ann"));
            AssertServedFromTheCache(() => ImmutableSortedSet.Create(1, 2));
            AssertServedFromTheCache(() => ImmutableSortedDictionary.Create<int, string>().Add(1, "ann"));
        }

        [Fact]
        public void Control_FrameworkSequences_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new LinkedList<int>(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new Queue<int>(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new Stack<int>(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new ConcurrentQueue<int>(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new ConcurrentStack<int>(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new ArrayList { 1, "ann" });
            AssertServedFromTheCache(() => new Queue(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new Stack(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new BitArray(new[] { true, false }));
            AssertServedFromTheCache(() => ImmutableArray.Create(1, 2));
            AssertServedFromTheCache(() => ImmutableList.Create(1, 2));
            AssertServedFromTheCache(() => ImmutableQueue.Create(1, 2));
            AssertServedFromTheCache(() => ImmutableStack.Create(1, 2));
            AssertServedFromTheCache<IEnumerable<string>>(() => Enumerable.Empty<string>());
        }

        [Fact]
        public void Control_FrameworkSequences_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(new LinkedList<int>(new[] { 1, 2 }), new LinkedList<int>(new[] { 2, 1 }), v => string.Join(",", v));
            AssertEachGetsItsOwn(new Queue<int>(new[] { 1, 2 }), new Queue<int>(new[] { 2, 1 }), v => string.Join(",", v));
            AssertEachGetsItsOwn(new Stack<int>(new[] { 1, 2 }), new Stack<int>(new[] { 2, 1 }), v => string.Join(",", v));
            AssertEachGetsItsOwn(new ArrayList { 1 }, new ArrayList { 2 }, v => v[0]!.ToString()!);
            AssertEachGetsItsOwn(new BitArray(new[] { true, false }), new BitArray(new[] { true, false, false }), v => v.Length.ToString());
            AssertEachGetsItsOwn(ImmutableArray.Create(1, 2), ImmutableArray.Create(1, 3), v => string.Join(",", v));
            AssertEachGetsItsOwn(ImmutableList.Create(1, 2), ImmutableList.Create(1, 3), v => string.Join(",", v));
            AssertEachGetsItsOwn(new HashSet<string> { "ann" }, new HashSet<string> { "bea" }, v => v.Single());
        }

        [Fact]
        public void AFrameworkCollectionThatKeepsMoreThanItsItems_IsMappedWithoutTheCache()
        {
            AssertMappedWithoutTheCache(new BlockingCollection<int> { 1 });
            AssertMappedWithoutTheCache(new ConcurrentBag<int> { 1 });
            AssertMappedWithoutTheCache(new ObservableCollection<int> { 1 });
            AssertMappedWithoutTheCache(new SortedList { ["ann"] = 1 });
            AssertMappedWithoutTheCache(new[] { "ann" }.ToFrozenSet());
            AssertMappedWithoutTheCache(default(ImmutableArray<int>));
        }

        [Fact]
        public void ABlockingCollectionThatTakesNoMore_IsNotSharedWithOneThatDoes()
        {
            var open = new BlockingCollection<int> { 1 };
            var closed = new BlockingCollection<int> { 1 };
            closed.CompleteAdding();

            AssertEachGetsItsOwn(open, closed, v => v.IsAddingCompleted.ToString());
        }

        [Fact]
        public void ATypeDeclaredElsewhereInAFrameworkNamespace_IsNotSharedBetweenSources()
        {
            AssertEachGetsItsOwn(new FpSecretBag<int>("alice") { 1 }, new FpSecretBag<int>("carol") { 1 }, v => v.Reveal());
            AssertEachGetsItsOwn(new FpLabelBag<int> { Label = "alice" }, new FpLabelBag<int> { Label = "carol" }, v => v.Label);
        }

        [Fact]
        public void ATypeNamedLikeAnImmutableCollectionInAnotherAssembly_IsNotSharedBetweenSources()
        {
            Forged(null);

            // The assembly's name is not proof either. Any assembly can be given this one.
            Forged("System.Collections.Immutable");
            AssertServedFromTheCache(() => ImmutableList.Create(1, 2));
        }

        private static void Forged(string? assembly)
        {
            var forged = Emit("System.Collections.Immutable.ImmutableList`1", new[] { ("_secret", typeof(string)) }, assembly: assembly, more: (type, _) =>
            {
                type.AddInterfaceImplementation(typeof(IEnumerable));
                var method = type.DefineMethod(
                    "GetEnumerator", MethodAttributes.Public | MethodAttributes.Virtual, typeof(IEnumerator), Type.EmptyTypes);
                var il = method.GetILGenerator();
                il.Emit(OpCodes.Call, typeof(Array).GetMethod(nameof(Array.Empty))!.MakeGenericMethod(typeof(object)));
                il.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator))!);
                il.Emit(OpCodes.Ret);
                type.DefineMethodOverride(method, typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator))!);
            });

            Assert.Empty((IEnumerable)Activator.CreateInstance(forged, "alice")!);
            AssertEachGetsItsOwn<object>(
                Activator.CreateInstance(forged, "alice")!, Activator.CreateInstance(forged, "carol")!, v => Hidden(v, "_secret"));
        }

        [Fact]
        public void ACollectionWrappedAroundAListWithPrivateState_IsNotSharedBetweenSources()
        {
            AssertEachGetsItsOwn(
                new FpWrappingCollection(new FpTaggedList("alice") { 1 }),
                new FpWrappingCollection(new FpTaggedList("carol") { 1 }),
                v => v.Reveal());
            AssertEachGetsItsOwn(
                new FpReadOnlyView(new FpTaggedList("alice") { 1 }),
                new FpReadOnlyView(new FpTaggedList("carol") { 1 }),
                v => v.Reveal());
            AssertEachGetsItsOwn(
                new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 }),
                new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["ann"] = 1 }),
                v => v.ContainsKey("ANN").ToString());
            AssertEachGetsItsOwn<ICollection<string>>(
                new Dictionary<string, int>(IgnoreCase) { ["ann"] = 1 }.Keys,
                new Dictionary<string, int> { ["ann"] = 1 }.Keys,
                v => v.Contains("ANN").ToString());
        }

        [Fact]
        public void Control_ViewsOverAPlainCollection_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => new FpOrders { 1, 2 });
            AssertServedFromTheCache(() => new Collection<int> { 1, 2 });
            AssertServedFromTheCache(() => new List<int> { 1, 2 }.AsReadOnly());
            AssertServedFromTheCache(() => Array.AsReadOnly(new[] { 1, 2 }));
            AssertServedFromTheCache(() => new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["ann"] = 1 }));
            AssertServedFromTheCache<IEnumerable<string>>(() => new Dictionary<string, int> { ["ann"] = 1 }.Keys);
            AssertServedFromTheCache<IEnumerable<int>>(() => new Dictionary<string, int> { ["ann"] = 1 }.Values);
        }

        [Fact]
        public void Control_ViewsOverAPlainCollection_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn(new FpOrders { 1 }, new FpOrders { 2 }, v => v[0].ToString());
            AssertEachGetsItsOwn(new List<int> { 1 }.AsReadOnly(), new List<int> { 2 }.AsReadOnly(), v => v[0].ToString());
            AssertEachGetsItsOwn(
                new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["ann"] = 1 }),
                new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["ann"] = 2 }),
                v => v["ann"].ToString());
            AssertEachGetsItsOwn<IEnumerable<string>>(
                new Dictionary<string, int> { ["ann"] = 1 }.Keys, new Dictionary<string, int> { ["bea"] = 1 }.Keys, v => v.Single());
            AssertEachGetsItsOwn<IEnumerable<int>>(
                new Dictionary<string, int> { ["ann"] = 1 }.Values, new Dictionary<string, int> { ["ann"] = 2 }.Values, v => v.Single().ToString());
        }

        [Fact]
        public async Task ASequenceThatConsumesWhatItReads_IsNeverEnumerated()
        {
            // Reading it to describe it would take the items from the queue, then wait for more.
            var queue = new BlockingCollection<int> { 1, 2, 3 };
            try
            {
                var source = Src(queue.GetConsumingEnumerable());
                var mapping = Task.Run(() =>
                {
                    var cache = NewCache();
                    source.MapToCachedAuto<FpDto<IEnumerable<int>>>(cache);
                    Assert.Throws<NotSupportedException>(
                        () => CachingExtensions.GenerateCacheKey(source, typeof(FpDto<IEnumerable<int>>)));
                    return cache.Count;
                });

                Assert.Same(mapping, await Task.WhenAny(mapping, Task.Delay(TimeSpan.FromSeconds(5))));
                Assert.Equal(0, await mapping);
                Assert.Equal(3, queue.Count);
            }
            finally
            {
                // Ends a read that did start, so a failing run does not leave a thread waiting.
                queue.CompleteAdding();
            }
        }

        [Fact]
        public void AnIteratorAFrameworkCollectionHandsOut_IsMappedWithoutTheCache() =>
            AssertMappedWithoutTheCache<IEnumerable<int>>(new SortedSet<int> { 1, 2 }.Reverse());

        // ---- Collection expressions: the compiler's own read-only lists --------------------------

        [Fact]
        public void Control_CollectionExpressionsBehindAReadOnlyInterface_AreServedFromTheCache()
        {
            AssertServedFromTheCache<IReadOnlyList<string>>(() => ["a", "b"]);
            AssertServedFromTheCache<IReadOnlyCollection<string>>(() => ["a"]);
            AssertServedFromTheCache<IEnumerable<int>>(() => [1, 2, 3]);
            AssertServedFromTheCache<IEnumerable<string>>(() => [.. new List<string> { "a" }.Where(s => s.Length > 0)]);
            AssertServedFromTheCache<IReadOnlyList<string>>(() => []);
        }

        [Fact]
        public void Control_CollectionExpressionsBehindAReadOnlyInterface_GetTheirOwnResult()
        {
            AssertEachGetsItsOwn<IReadOnlyList<string>>(["a", "b"], ["a", "c"], v => string.Join(",", v));
            AssertEachGetsItsOwn<IReadOnlyCollection<string>>(["a"], ["b"], v => v.Single());
            AssertEachGetsItsOwn<IEnumerable<int>>([1, 2, 3], [1, 2, 4], v => string.Join(",", v));
            AssertEachGetsItsOwn<IEnumerable<string>>(
                [.. new List<string> { "a" }.Where(s => s.Length > 0)],
                [.. new List<string> { "b" }.Where(s => s.Length > 0)],
                v => v.Single());
            AssertEachGetsItsOwn<IReadOnlyCollection<FpNote>>([new FpNote("alice")], [new FpNote("carol")], v => v.Single().Reveal());
        }

        [Fact]
        public void ATypeNamedLikeTheCompilersListWithASecondField_IsNotSharedBetweenSources()
        {
            // The compiler's lists hold one field, and that field is described in their place.
            var pair = Emit("<>z__ReadOnlyPair", new[] { ("_items", typeof(int[])), ("_tag", typeof(string)) });

            AssertEachGetsItsOwn<object>(
                Activator.CreateInstance(pair, new[] { 1 }, "alice")!,
                Activator.CreateInstance(pair, new[] { 1 }, "carol")!,
                v => Hidden(v, "_tag"));
        }

        [Fact]
        public void ATypeNamedLikeTheCompilersListOverABaseWithAFieldOfItsOwn_IsNotSharedBetweenSources()
        {
            // Asking a type for its fields leaves out the private ones of its base, so this type
            // showed one field and the note its base keeps was never read.
            var stamped = Emit("<>z__ReadOnlyStamped", new[] { ("_items", typeof(int[])) }, parent: typeof(FpStamped));
            var alice = (FpStamped)Activator.CreateInstance(stamped, new[] { 1 })!;
            var carol = (FpStamped)Activator.CreateInstance(stamped, new[] { 1 })!;
            alice.Annotate("alice");
            carol.Annotate("carol");

            AssertEachGetsItsOwn<object>(alice, carol, v => ((FpStamped)v).Note());
        }

        // ---- Branches of the rule that only a type no C# source can declare reaches --------------

        /// <summary>A class built at run time: private fields, and a constructor that sets them in order.</summary>
        private static Type Emit(
            string name, (string Name, Type Type)[] fields, Action<TypeBuilder, FieldBuilder[]>? more = null, string? assembly = null,
            Type? parent = null)
        {
            parent ??= typeof(object);
            var type = AssemblyBuilder
                .DefineDynamicAssembly(new AssemblyName(assembly ?? "FpEmitted" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run)
                .DefineDynamicModule("main")
                .DefineType(name, TypeAttributes.Public | TypeAttributes.Class, parent);
            var built = fields.Select(f => type.DefineField(f.Name, f.Type, FieldAttributes.Private)).ToArray();

            var il = type
                .DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, fields.Select(f => f.Type).ToArray())
                .GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, parent.GetConstructor(Type.EmptyTypes)!);
            for (var i = 0; i < built.Length; i++)
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarg, i + 1);
                il.Emit(OpCodes.Stfld, built[i]);
            }

            il.Emit(OpCodes.Ret);
            more?.Invoke(type, built);
            return type.CreateType();
        }

        private static string Hidden(object value, string field) =>
            value.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(value)!.ToString()!;

        [Fact]
        public void AFieldNamedLikeAnAnonymousTypesInATypeTheCompilerDidNotWrite_IsNotSharedBetweenSources()
        {
            // The getter answers 1 for 5 and for 7, the way the field keyword allowed.
            var type = Emit("FpNotAnonymous", new[] { ("<Level>i__Field", typeof(int)) }, (builder, fields) =>
            {
                var getter = builder.DefineMethod(
                    "get_Level", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.HideBySig, typeof(int), Type.EmptyTypes);
                var il = getter.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fields[0]);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Cgt);
                il.Emit(OpCodes.Ret);
                builder.DefineProperty("Level", PropertyAttributes.None, typeof(int), null).SetGetMethod(getter);
            });

            var five = Activator.CreateInstance(type, 5)!;
            var seven = Activator.CreateInstance(type, 7)!;
            Assert.Equal(1, type.GetProperty("Level")!.GetValue(five));
            Assert.Equal(1, type.GetProperty("Level")!.GetValue(seven));

            AssertEachGetsItsOwn(five, seven, v => Hidden(v, "<Level>i__Field"));
        }

        [Fact]
        public void ATypeNamedLikeDateOnlyInAnotherAssembly_IsNotSharedBetweenSources()
        {
            // DateOnly is matched by name, so the name alone must not be enough.
            var forged = Emit("System.DateOnly", new[] { ("_day", typeof(int)) }, (builder, _) =>
            {
                var format = typeof(IFormattable).GetMethod(nameof(IFormattable.ToString))!;
                builder.AddInterfaceImplementation(typeof(IFormattable));
                var method = builder.DefineMethod(
                    "ToString", MethodAttributes.Public | MethodAttributes.Virtual, typeof(string), new[] { typeof(string), typeof(IFormatProvider) });
                var il = method.GetILGenerator();
                il.Emit(OpCodes.Ldstr, "2026-01-02");
                il.Emit(OpCodes.Ret);
                builder.DefineMethodOverride(method, format);
            });

            var first = Activator.CreateInstance(forged, 1)!;
            Assert.Equal("2026-01-02", ((IFormattable)first).ToString("O", CultureInfo.InvariantCulture));

            AssertEachGetsItsOwn(first, Activator.CreateInstance(forged, 2)!, v => Hidden(v, "_day"));
        }

        [Fact]
        public void AnArrayThatDoesNotStartAtZero_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn(
                Array.CreateInstance(typeof(int), new[] { 2 }, new[] { 1 }),
                Array.CreateInstance(typeof(int), new[] { 2 }, new[] { 5 }),
                v => v.GetLowerBound(0).ToString());

        [Fact]
        public void ASubclassOfAFrameworkValueFromAnotherAssembly_IsNotSharedBetweenSources() =>
            AssertEachGetsItsOwn<IPAddress>(new FpTaggedAddress("alice"), new FpTaggedAddress("carol"), v => ((FpTaggedAddress)v).Reveal());

        [Fact]
        public void UrisThatDifferOnlyInHowTheyWereBuilt_DoNotShareACacheEntry()
        {
#pragma warning disable CS0618 // The one way to set UserEscaped.
            AssertEachGetsItsOwn(new Uri("http://example.com/a%20b", true), new Uri("http://example.com/a%20b", false), v => v.UserEscaped.ToString());
#pragma warning restore CS0618

            // A rooted path is a file when an absolute Uri is asked for. Windows refuses to build it.
            if (!OperatingSystem.IsWindows())
            {
                AssertEachGetsItsOwn(new Uri("/a", UriKind.Absolute), new Uri("/a", UriKind.Relative), v => v.IsAbsoluteUri.ToString());
            }
        }

        [Fact]
        public void AUriBuiltWithoutCanonicalization_IsMappedWithoutTheCache()
        {
            // Nothing public says a Uri was built this way, and its members answer differently.
            var raw = new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true };
            static string Path(Uri uri)
            {
                try
                {
                    return uri.GetComponents(UriComponents.Path, UriFormat.Unescaped);
                }
                catch (InvalidOperationException)
                {
                    return "refused";
                }
            }

            AssertEachGetsItsOwn(new Uri("http://example.com/b"), new Uri("http://example.com/b", in raw), Path);
            AssertMappedWithoutTheCache(new Uri("http://example.com/b", in raw));
        }

        // ---- Leaves whose text was not all of them ------------------------------------------------

        [Fact]
        public void NumbersThatDifferOnlyInTheirBits_DoNotShareACacheEntry()
        {
            var otherNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000001);

            AssertEachGetsItsOwn(0.0m, new decimal(0, 0, 0, true, 1), v => decimal.IsNegative(v).ToString());
            AssertEachGetsItsOwn(1.0m, 1.00m, v => v.ToString(CultureInfo.InvariantCulture));
            AssertEachGetsItsOwn(double.NaN, otherNaN, v => BitConverter.DoubleToInt64Bits(v).ToString("x"));
            AssertEachGetsItsOwn(0.0, -0.0, v => BitConverter.DoubleToInt64Bits(v).ToString("x"));
            AssertEachGetsItsOwn(float.NaN, BitConverter.Int32BitsToSingle(0x7FC00001), v => BitConverter.SingleToInt32Bits(v).ToString("x"));
            AssertEachGetsItsOwn(Half.NaN, BitConverter.UInt16BitsToHalf(0x7E01), v => BitConverter.HalfToUInt16Bits(v).ToString("x"));
            AssertEachGetsItsOwn(new Complex(double.NaN, 1), new Complex(otherNaN, 1), v => BitConverter.DoubleToInt64Bits(v.Real).ToString("x"));
        }

        [Fact]
        public void Control_Numbers_AreServedFromTheCache()
        {
            AssertServedFromTheCache(() => 1.5m);
            AssertServedFromTheCache(() => decimal.MinValue);
            AssertServedFromTheCache(() => 1.5);
            AssertServedFromTheCache(() => double.NaN);
            AssertServedFromTheCache(() => -2.5f);
            AssertServedFromTheCache(() => FpWide.Top);
            AssertServedFromTheCache(() => FpSign.Negative);
        }

        [Fact]
        public void AnEnum_IsKeyedByItsNumberWhateverTheThreadCulture()
        {
            // Where the culture's negative sign is empty, -1 and 1 used to read the same.
            var before = CultureInfo.CurrentCulture;
            var signless = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            signless.NumberFormat.NegativeSign = "";
            try
            {
                CultureInfo.CurrentCulture = signless;
                AssertEachGetsItsOwn(FpSign.Negative, FpSign.Positive, v => ((int)v).ToString(CultureInfo.InvariantCulture));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }

            AssertEachGetsItsOwn(FpWide.Top, FpWide.Next, v => ((ulong)v).ToString(CultureInfo.InvariantCulture));
        }

        // ---- The key GenerateCacheKey hands out ---------------------------------------------------

        [Fact]
        public void GenerateCacheKey_StringsThatDifferInAnUnpairedSurrogate_GetDifferentKeys()
        {
            // Half an emoji, as Substring leaves it. MapToCached trusts the key it is given.
            var a = new FpPlain { Id = 1, Name = "x\uD800" };
            var b = new FpPlain { Id = 1, Name = "x\uD801" };
            var keyA = CachingExtensions.GenerateCacheKey(a, typeof(FpPlainDto));
            var keyB = CachingExtensions.GenerateCacheKey(b, typeof(FpPlainDto));

            Assert.NotEqual(keyA, keyB);

            var cache = NewCache();
            Assert.Equal("x\uD800", a.MapToCached<FpPlainDto>(cache, keyA)!.Name);
            Assert.Equal("x\uD801", b.MapToCached<FpPlainDto>(cache, keyB)!.Name);
        }

        [Fact]
        public void GenerateCacheKey_StringsThatDifferInTheHighByteOfACharacter_GetDifferentKeys()
        {
            var keyA = CachingExtensions.GenerateCacheKey(new FpPlain { Id = 1, Name = "\u0100" }, typeof(FpPlainDto));
            var keyB = CachingExtensions.GenerateCacheKey(new FpPlain { Id = 1, Name = "\u0200" }, typeof(FpPlainDto));

            Assert.NotEqual(keyA, keyB);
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

        [Fact]
        public async Task MapToCachedAsync_ADictionaryWhoseComparerJsonDoesNotCarry_IsNotStored()
        {
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
            var source = Src(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["ann"] = 1 });

            var first = await source.MapToCachedAsync<FpDto<Dictionary<string, int>>>(cache, "fp-comparer");
            var second = await source.MapToCachedAsync<FpDto<Dictionary<string, int>>>(cache, "fp-comparer");

            Assert.True(first!.Value.ContainsKey("ANN"));
            Assert.True(second!.Value.ContainsKey("ANN"));
            Assert.Null(await cache.GetAsync("fp-comparer"));
        }

        [Fact]
        public async Task MapToCachedAsync_AnEntryStoredBeforeTheComparerCheck_IsMappedAgain()
        {
            // 2.5.0 stored a dictionary whatever its comparer, under a header that still matched,
            // so its entry came back after the upgrade as a dictionary that tells "ANN" from "ann".
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
            var name = typeof(FpDto<Dictionary<string, int>>).AssemblyQualifiedName!;
            var stored = System.Text.Encoding.UTF8.GetBytes(
                "mapsicle:1:" + name.Length + ":" + name + "\n{\"Id\":0,\"Value\":{\"ann\":1}}");
            await cache.SetAsync("fp-legacy", stored);

            var source = Src(new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["ann"] = 2 });
            var mapped = await source.MapToCachedAsync<FpDto<Dictionary<string, int>>>(cache, "fp-legacy");

            Assert.Equal(2, mapped!.Value["ANN"]);
        }

        [Fact]
        public async Task MapToCachedAsync_AnEntryStoredByAnEarlierVersion_IsReplaced()
        {
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
            var name = typeof(FpPlainDto).AssemblyQualifiedName!;
            var stored = System.Text.Encoding.UTF8.GetBytes(
                "mapsicle:1:" + name.Length + ":" + name + "\n{\"Id\":1,\"Name\":\"old\"}");
            await cache.SetAsync("fp-legacy-plain", stored);

            var miss = await new FpPlain { Id = 1, Name = "new" }.MapToCachedAsync<FpPlainDto>(cache, "fp-legacy-plain");
            var hit = await new FpPlain { Id = 1, Name = "newer" }.MapToCachedAsync<FpPlainDto>(cache, "fp-legacy-plain");

            Assert.Equal("new", miss!.Name);
            Assert.Equal("new", hit!.Name);
        }

        [Fact]
        public async Task Control_MapToCachedAsync_CollectionsJsonRebuildsAsTheyWere_AreStillStored()
        {
            IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

            await Src(new Dictionary<string, int> { ["ann"] = 1 }).MapToCachedAsync<FpDto<Dictionary<string, int>>>(cache, "fp-default");
            Assert.NotNull(await cache.GetAsync("fp-default"));

            // The copy read back from JSON has room for four. A list's capacity is not part of its
            // description, or no result holding a list sized to fit would ever be stored.
            var sized = new List<int>(3) { 1, 2, 3 };
            Assert.Equal(3, sized.Capacity);
            await Src(sized).MapToCachedAsync<FpDto<List<int>>>(cache, "fp-sized");
            Assert.NotNull(await cache.GetAsync("fp-sized"));
        }
    }
}

namespace System.Collections.Generic
{
    // What a package that declares its own types in a framework namespace would ship.
    public class FpSecretBag<T> : IEnumerable<T>
    {
        private readonly List<T> _items = new List<T>();
        private readonly string _secret;
        public FpSecretBag(string secret) => _secret = secret;
        public void Add(T item) => _items.Add(item);
        public string Reveal() => _secret;
        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class FpLabelBag<T> : IEnumerable<T>
    {
        public List<T> Items { get; set; } = new List<T>();
        public string Label { get; set; } = "";
        public void Add(T item) => Items.Add(item);
        public IEnumerator<T> GetEnumerator() => Items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
