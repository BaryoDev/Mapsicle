using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Runtime.Serialization;
using AutoMapper;
using Xunit;
using Core = Mapsicle.Mapper;

namespace Mapsicle.Compat.Tests;

/// <summary>
/// The rules shared with Mapsicle's core give what AutoMapper gives, and each rule kept apart in
/// AutoMapperConversions.cs really does differ.
/// </summary>
[Collection("StaticMapperTests")]
public class CoreRuleTests
{
    public class Holder<T>
    {
        public T Value { get; set; } = default!;
    }

    public enum Same { Zero, One, Two }

    public enum Reordered { Two = 5, One = 6, zero = 7 }

    public enum Fewer { One = 40, Nothing = 0 }

    [Flags]
    public enum Rights { None = 0, Read = 1, Write = 2 }

    [Flags]
    public enum OtherRights { None = 0, Read = 4, Write = 8 }

    public enum Aliased { First = 1, Primary = 1, Second = 2 }

    public enum Unaliased { Primary = 10, First = 20, Second = 30 }

    public enum Wide : long { Small = 1, Huge = long.MaxValue }

    public enum Named { [EnumMember(Value = "in-progress")] InProgress = 1 }

    public struct Formatless
    {
        public override readonly string ToString() => "formatless";
    }

    private static readonly IMapper Empty = new MapperConfiguration(_ => { }).CreateMapper();

    private static TTo Mapped<TFrom, TTo>(TFrom value) =>
        new MapperConfiguration(cfg => cfg.CreateMap<Holder<TFrom>, Holder<TTo>>()).CreateMapper().Map<Holder<TTo>>(new Holder<TFrom> { Value = value }).Value;

    private static TTo ByCore<TFrom, TTo>(TFrom value) => Core.MapTo<Holder<TTo>>(new Holder<TFrom> { Value = value })!.Value;

    public static TheoryData<object, Type> Widenings()
    {
        Type[] toDecimal = [typeof(double), typeof(decimal)];
        Type[] fromShort = [typeof(int), typeof(long), typeof(float), .. toDecimal];
        (object Value, Type[] Targets)[] pairs =
        [
            (sbyte.MinValue, [typeof(short), .. fromShort]),
            (byte.MaxValue, [typeof(short), typeof(ushort), typeof(uint), typeof(ulong), .. fromShort]),
            (short.MinValue, fromShort),
            (ushort.MaxValue, [typeof(uint), typeof(ulong), .. fromShort]),
            (int.MinValue, [typeof(long), .. toDecimal]),
            (int.MaxValue, [typeof(long), .. toDecimal]),
            (uint.MaxValue, [typeof(long), typeof(ulong), .. toDecimal]),
            (long.MinValue, [typeof(decimal)]),
            (ulong.MaxValue, [typeof(decimal)]),
            (float.MinValue, [typeof(double)]),
            (float.NaN, [typeof(double)]),
            (1.1f, [typeof(double)]),
            (decimal.MinValue, [typeof(double)]),
            (0.1m, [typeof(double)]),
            ('x', [typeof(ushort), typeof(uint), typeof(ulong), .. fromShort]),
        ];
        var data = new TheoryData<object, Type>();
        foreach (var (value, targets) in pairs)
        {
            foreach (var target in targets)
            {
                data.Add(value, target);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Widenings))]
    public void WideningANumberIsWhatConvertGives(object value, Type target)
    {
        object? expected;
        try
        {
            expected = Convert.ChangeType(value, target, CultureInfo.InvariantCulture);
        }
        catch (InvalidCastException)
        {
            Assert.ThrowsAny<AutoMapperMappingException>(() => Empty.Map(value, value.GetType(), target));
            return;
        }
        Assert.Equal(expected, Empty.Map(value, value.GetType(), target));
    }

    [Theory]
    [InlineData(typeof(int), typeof(long), false)]
    [InlineData(typeof(float), typeof(double), false)]
    [InlineData(typeof(long), typeof(int), true)]
    [InlineData(typeof(int), typeof(float), true)]
    public void OnlyAPairThatCanLoseSomethingGoesThroughConvert(Type from, Type to, bool converts)
    {
        Assert.Equal(converts, CallsMadeBy(from, to).Contains("To" + to.Name));
    }

    [Fact]
    public void NarrowingRoundsOrThrowsWhereTheCoreLeavesTheMemberAlone()
    {
        Assert.Equal(2, Mapped<double, int>(1.6));
        Assert.Equal(0, ByCore<double, int>(1.6));
        Assert.IsType<OverflowException>(Assert.Throws<AutoMapperMappingException>(() => Mapped<long, int>(long.MaxValue)).InnerException);
        Assert.Equal(0, ByCore<long, int>(long.MaxValue));
    }

    [Fact]
    public void TextIsWrittenInTheCurrentCultureWhereTheCoreIsInvariant()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("1234,5", Mapped<decimal, string>(1234.5m));
            Assert.Equal("1234.5", ByCore<decimal, string>(1234.5m));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void ValuesWithoutAFormatOfTheirOwnBecomeTextAsInTheCore()
    {
        Assert.Equal("True", Mapped<bool, string>(true));
        Assert.Equal(ByCore<bool, string>(true), Mapped<bool, string>(true));
        Assert.Equal("formatless", Mapped<Formatless, string>(default));
        Assert.Equal("Two", Mapped<Same, string>(Same.Two));
        Assert.Equal(ByCore<Same, string>(Same.Two), Mapped<Same, string>(Same.Two));
    }

    [Fact]
    public void EnumMemberNamesAreReadWhereTheCoreDoesNot()
    {
        Assert.Equal("in-progress", Mapped<Named, string>(Named.InProgress));
        Assert.Equal("InProgress", ByCore<Named, string>(Named.InProgress));
        Assert.Equal(Named.InProgress, Mapped<string, Named>("in-progress"));
    }

    [Fact]
    public void TextThatNamesNoEnumMemberThrowsWhereTheCoreGivesZero()
    {
        Assert.IsType<ArgumentException>(Assert.Throws<AutoMapperMappingException>(() => Mapped<string, Same>("Three")).InnerException);
        Assert.Equal(Same.Zero, ByCore<string, Same>("Three"));
        Assert.Equal(Same.One, Mapped<string, Same>("one"));
    }

    [Fact]
    public void AnEnumWithoutTheNameGivesTheNumberWhereTheCoreGivesZero()
    {
        Assert.Equal((Fewer)2, Mapped<Same, Fewer>(Same.Two));
        Assert.Equal(Fewer.Nothing, ByCore<Same, Fewer>(Same.Two));
    }

    [Fact]
    public void EveryEnumPairGivesWhatParsingTheNameGives()
    {
        Compare<Same, Reordered>(-1, 0, 1, 2, 3, 99);
        Compare<Same, Fewer>(-1, 0, 1, 2, 3, 99);
        Compare<Reordered, Same>(0, 5, 6, 7, 8);
        Compare<Rights, OtherRights>(0, 1, 2, 3, 4, 7);
        Compare<OtherRights, Rights>(0, 4, 8, 12, 16);
        Compare<Aliased, Unaliased>(0, 1, 2, 3);
        Compare<Same, Wide>(0, 1, 2);
        Compare<Wide, Same>(0, 1, 2, long.MaxValue, 1L << 32);

        static void Compare<TFrom, TTo>(params long[] numbers) where TFrom : struct, Enum where TTo : struct, Enum
        {
            foreach (var number in numbers)
            {
                var value = (TFrom)Enum.ToObject(typeof(TFrom), number);
                var expected = Enum.TryParse<TTo>(value.ToString(), true, out var parsed) ? parsed : (TTo)Enum.ToObject(typeof(TTo), number);

                Assert.Equal(expected, Mapped<TFrom, TTo>(value));
            }
        }
    }

    [Fact]
    public void AnEnumWithEveryNameUsesTheCoresSwitch()
    {
        Assert.DoesNotContain("TryParse", CallsMadeBy(typeof(Same), typeof(Reordered)));
        Assert.Contains("TryParse", CallsMadeBy(typeof(Same), typeof(Fewer)));
    }

    private static List<string> CallsMadeBy(Type from, Type to)
    {
        var calls = new Calls();
        calls.Visit(Empty.ConfigurationProvider.BuildExecutionPlan(from, to));
        return calls.Names;
    }

    private class Calls : ExpressionVisitor
    {
        internal List<string> Names { get; } = [];

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            Names.Add(node.Method.Name);
            return base.VisitMethodCall(node);
        }
    }

    [Fact]
    public void AnEnumAndItsNumberMapBothWaysWhereTheCoreHasOne()
    {
        Assert.Equal(2, Mapped<Same, int>(Same.Two));
        Assert.Equal(2, ByCore<Same, int>(Same.Two));
        Assert.Equal(Same.Two, Mapped<int, Same>(2));
        Assert.Equal(Same.Zero, ByCore<int, Same>(2));
    }

    [Fact]
    public void ParsedTypesMapWhereTheCoreLeavesThemAlone()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id, Mapped<string, Guid>(id.ToString()));
        Assert.Equal(Guid.Empty, ByCore<string, Guid>(id.ToString()));
        Assert.IsType<FormatException>(Assert.Throws<AutoMapperMappingException>(() => Mapped<string, Guid>("not one")).InnerException);
    }

    [Fact]
    public void ADateTimeBecomesAnOffsetAsInTheCore()
    {
        var date = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Utc);

        Assert.Equal(new DateTimeOffset(date), Mapped<DateTime, DateTimeOffset>(date));
        Assert.Equal(ByCore<DateTime, DateTimeOffset>(date), Mapped<DateTime, DateTimeOffset>(date));
    }

    [Fact]
    public void AMemberOfTheSameTypeIsSharedAsInTheCore()
    {
        var inner = new Holder<int> { Value = 3 };

        Assert.Same(inner, Mapped<Holder<int>, Holder<int>>(inner));
        Assert.Same(inner, ByCore<Holder<int>, Holder<int>>(inner));
        Assert.Same(inner, Mapped<Holder<int>, object>(inner));
    }

    [Fact]
    public void ANullItemSeenAsABaseTypeStaysNullEvenWhenNullsAreReplaced()
    {
        var mapper = new MapperConfiguration(cfg => cfg.AllowNullDestinationValues = false).CreateMapper();

        Assert.Equal([null], mapper.Map<List<object?>>(new List<string?> { null }));
    }

    public class Level1 { public Level2 L { get; set; } = new(); }
    public class Level2 { public Level3 L { get; set; } = new(); }
    public class Level3 { public Level4 L { get; set; } = new(); }
    public class Level4 { public Level5 L { get; set; } = new(); }
    public class Level5 { public int Value { get; set; } = 9; }

    public class FlatLevels
    {
        public int LLLLValue { get; set; }
    }

    [Fact]
    public void FlatteningGoesDeeperThanTheCore()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Level1, FlatLevels>()).CreateMapper();

        Assert.Equal(9, mapper.Map<FlatLevels>(new Level1()).LLLLValue);
        Assert.Equal(0, Core.MapTo<FlatLevels>(new Level1())!.LLLLValue);
    }

    public class WithMethod
    {
        public string GetTitle() => "from a method";
    }

    public class Titled
    {
        public string? Title { get; set; }
    }

    [Fact]
    public void GetMethodsAreSourcesWhereTheCoreReadsPropertiesAndFields()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<WithMethod, Titled>()).CreateMapper();

        Assert.Equal("from a method", mapper.Map<Titled>(new WithMethod()).Title);
        Assert.Null(Core.MapTo<Titled>(new WithMethod())!.Title);
    }

    public class OnlyA { public int A { get; set; } = 1; }

    public class OptionalArgument(int a, OptionalArgument.Kind kind = OptionalArgument.Kind.Special, decimal rate = 2.5m)
    {
        public enum Kind { Ordinary, Special }

        public int First { get; } = a;
        public Kind OfKind { get; } = kind;
        public decimal At { get; } = rate;
    }

    [Fact]
    public void AnOmittedOptionalArgumentGetsItsDeclaredDefaultAsInTheCore()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<OnlyA, OptionalArgument>()).CreateMapper();

        var mapped = mapper.Map<OptionalArgument>(new OnlyA());

        Assert.Equal((1, OptionalArgument.Kind.Special, 2.5m), (mapped.First, mapped.OfKind, mapped.At));
    }

    [Fact]
    public void ItemsThatDoNotConvertThrowWhereTheCoreLeavesTheCollectionAlone()
    {
        Assert.IsType<FormatException>(Assert.Throws<AutoMapperMappingException>(() => Mapped<List<string>, List<Guid>>(["not one"])).InnerException);
        Assert.Null(ByCore<List<string>, List<Guid>>(["not one"]));
        Assert.Equal([1, 2], Mapped<List<string>, HashSet<int>>(["1", "2"]));
    }

    public class TwoSequences : IEnumerable<string>, IEnumerable<int>
    {
        IEnumerator<string> IEnumerable<string>.GetEnumerator() => new List<string> { "a" }.GetEnumerator();
        public IEnumerator<int> GetEnumerator() => Enumerable.Range(1, 2).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void OfTwoSequencesTheLastIsReadWhereTheCoreTakesTheFirst()
    {
        Assert.Equal([1, 2], Mapped<TwoSequences, List<int>>(new()));
        Assert.Null(ByCore<TwoSequences, List<int>>(new()));
    }

    [Fact]
    public void ANullSourceEmptiesTheListAlreadyThereWhereTheCoreReplacesIt()
    {
        var there = new List<int> { 1 };

        Assert.Same(there, Empty.Map((List<int>?)null, there));
        Assert.Empty(there);
        Assert.Empty(Mapped<List<int>?, List<int>>(null));
        Assert.Null(ByCore<List<int>?, List<int>>(null));
    }

    [Fact]
    public void ANullNumberIsZeroAsInTheCore()
    {
        Assert.Equal(0, Mapped<int?, int>(null));
        Assert.Equal(7, Mapped<int?, int>(7));
        Assert.Equal(7L, Mapped<int?, long>(7));
        Assert.Null(Mapped<int?, long?>(null));
        Assert.Equal(ByCore<int?, long?>(7), Mapped<int?, long?>(7));
    }
}
