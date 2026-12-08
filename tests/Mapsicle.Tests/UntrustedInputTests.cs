using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// What happens when the source of a mapping is not trusted.
    /// </summary>
    /// <remarks>
    /// The honest answer, pinned here so nobody has to infer it from the implementation: a mapper
    /// copies every matching property it can, and that is the whole point of one. Pointed at a
    /// request body it will happily set any property whose name lines up, including one the caller
    /// had no business setting. This is true of AutoMapper and of every convention mapper.
    ///
    /// So these tests exist to state the boundary rather than to claim a defence Mapsicle does not
    /// have:
    ///
    ///   - over-posting works, and the safe pattern is to map untrusted input into a DTO that
    ///     contains only the fields a caller may set, never straight into a domain entity;
    ///   - <see cref="IgnoreMapAttribute"/> is a real control and is honoured on every entry point,
    ///     which is what makes the DTO pattern enforceable when a shared type is unavoidable;
    ///   - values are copied, never interpreted, so nothing in a string is executed or parsed;
    ///   - a value of the wrong type is dropped rather than coerced or thrown.
    ///
    /// A test here failing means a documented security property changed.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class UntrustedInputTests
    {
        // ---- Over-posting -----------------------------------------------------------------------

        // Documents the exposure rather than asserting a defence. Mapping a hostile dictionary
        // straight into an entity sets whatever lines up, so the guidance is to map into a DTO.
        [Fact]
        public void MappingUntrustedKeysIntoAnEntity_SetsEveryMatchingProperty()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?>
            {
                ["Email"] = "user@example.com",
                ["IsAdmin"] = true,
                ["Balance"] = 999_999m,
            };

            var entity = hostile.MapTo<UntrustedAccount>();

            Assert.Equal("user@example.com", entity!.Email);
            Assert.True(entity.IsAdmin);
            Assert.Equal(999_999m, entity.Balance);
        }

        // The recommended pattern, asserted so the README's advice is backed by a running test: a
        // DTO holding only the settable fields cannot carry a privilege field at all.
        [Fact]
        public void MappingUntrustedKeysIntoADto_CannotReachFieldsTheDtoDoesNotHave()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?>
            {
                ["Email"] = "user@example.com",
                ["IsAdmin"] = true,
                ["Balance"] = 999_999m,
            };

            var dto = hostile.MapTo<UntrustedAccountDto>();
            var entity = new UntrustedAccount { IsAdmin = false, Balance = 10m };
            dto.Map(entity);

            Assert.Equal("user@example.com", entity.Email);
            Assert.False(entity.IsAdmin);
            Assert.Equal(10m, entity.Balance);
        }

        // ---- IgnoreMap as an enforceable control ------------------------------------------------

        [Fact]
        public void IgnoreMap_IsHonouredOnTheDictionaryPath()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?>
            {
                ["Email"] = "user@example.com",
                ["InternalNote"] = "injected",
            };

            var entity = hostile.MapTo<UntrustedAccount>();

            Assert.Equal("user@example.com", entity!.Email);
            Assert.Equal(string.Empty, entity.InternalNote);
        }

        [Fact]
        public void IgnoreMap_IsHonouredOnTheObjectPath()
        {
            Mapper.ClearCache();

            var source = new UntrustedIncoming { Email = "user@example.com", InternalNote = "injected" };

            var entity = source.MapTo<UntrustedAccount>();

            Assert.Equal(string.Empty, entity!.InternalNote);
        }

        [Fact]
        public void IgnoreMap_IsHonouredByAMapperInstance()
        {
            using var mapper = MapperFactory.Create();

            var source = new UntrustedIncoming { Email = "user@example.com", InternalNote = "injected" };

            var entity = mapper.MapTo<UntrustedAccount>(source);

            Assert.Equal(string.Empty, entity!.InternalNote);
        }

        // ---- IgnoreMap on a member the constructor fills ----------------------------------------

        // A positional record, and any type with no parameterless constructor, is built through its
        // constructor. Those paths matched a parameter to a source member by name and never read
        // the attribute, so IsAdmin arrived true through every door while the same member behind a
        // setter was left alone. One case per door, so a door that is fixed cannot hide one that
        // is not.
        public static TheoryData<string> Doors => new() { "object", "typed", "instance", "dictionary" };

        private static T? Through<TSource, T>(string door, TSource body)
        {
            Mapper.ClearCache();

            switch (door)
            {
                case "object":
                    return ((object)body!).MapTo<T>();
                case "typed":
                    return body.MapTo<TSource, T>();
                case "instance":
                    using (var mapper = MapperFactory.Create())
                    {
                        return mapper.MapTo<T>(body);
                    }
                case "dictionary":
                    IDictionary<string, object?> form = body.ToDictionary();
                    return form.MapTo<T>();
                default:
                    throw new ArgumentOutOfRangeException(nameof(door), door, "not a door");
            }
        }

        private static CtorSignup Hostile() =>
            new() { Name = "mallory", IsAdmin = true, Role = "admin", Locked = false, Level = CtorLevel.Admin };

        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAPositionalRecordMember_IsHonoured(string door)
        {
            var account = Through<CtorSignup, CtorAccount>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.False(account.IsAdmin);
        }

        // The control. The same record without the attribute still receives the member, so the
        // case above is not passing because the constructor stopped binding altogether.
        [Theory]
        [MemberData(nameof(Doors))]
        public void Control_APositionalRecordMemberWithoutIgnoreMap_IsStillBound(string door)
        {
            var account = Through<CtorSignup, CtorOpenAccount>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.True(account.IsAdmin);
        }

        // A class with a constructor and get-only properties, where the parameter is isAdmin and
        // the property is IsAdmin.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAGetOnlyMemberWhoseParameterDiffersByCase_IsHonoured(string door)
        {
            var ledger = Through<CtorSignup, CtorLedger>(door, Hostile())!;

            Assert.Equal("mallory", ledger.Name);
            Assert.False(ledger.IsAdmin);
        }

        // Nothing else maps a property that is not public, but the constructor reaches it.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAConstructorMemberThatIsNotPublic_IsHonoured(string door)
        {
            var hidden = Through<CtorSignup, CtorHidden>(door, Hostile())!;

            Assert.Equal("mallory", hidden.Name);
            Assert.False(hidden.IsAdmin);
        }

        // An ignored member behind a setter keeps its initialiser. The nearest a constructor comes
        // to that is the default its parameter declares, and the default of the type instead would
        // turn Locked = true into false.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAConstructorMember_LeavesTheDefaultTheParameterDeclares(string door)
        {
            var account = Through<CtorSignup, CtorDefaulted>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.Equal("user", account.Role);
            Assert.True(account.Locked);
            Assert.Equal(CtorLevel.Basic, account.Level);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnANullableConstructorMember_LeavesItNull(string door)
        {
            var account = Through<CtorSignup, CtorNullable>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.Null(account.IsAdmin);
        }

        [Theory]
        [InlineData("object")]
        [InlineData("typed")]
        [InlineData("instance")]
        public void IgnoreMap_OnARecordInsideACollection_IsHonoured(string door)
        {
            var team = Through<CtorTeamSource, CtorTeam>(door, new CtorTeamSource { Members = { Hostile() } })!;

            var member = Assert.Single(team.Members);
            Assert.Equal("mallory", member.Name);
            Assert.False(member.IsAdmin);
        }

        // Two shapes that were never affected, pinned so they stay that way: a record struct and a
        // type with required init members are both built with no arguments and filled through
        // their setters, which is the path that always read the attribute.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnARecordStructMember_IsHonoured(string door)
        {
            var account = Through<CtorSignup, CtorStruct>(door, Hostile());

            Assert.Equal("mallory", account.Name);
            Assert.False(account.IsAdmin);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnARequiredInitMember_IsHonoured(string door)
        {
            var account = Through<CtorSignup, CtorRequired>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.False(account.IsAdmin);
        }

        // ---- Values are copied, never interpreted -----------------------------------------------

        [Theory]
        [InlineData("'; DROP TABLE Users; --")]
        [InlineData("<script>alert(1)</script>")]
        [InlineData("{0}{1}{2}")]
        [InlineData("${jndi:ldap://example.invalid/a}")]
        [InlineData("../../../../etc/passwd")]
        [InlineData("\0embedded null")]
        public void HostileStringValues_ArriveByteForByte(string payload)
        {
            Mapper.ClearCache();

            var dest = new UntrustedIncoming { Email = payload }.MapTo<UntrustedAccountDto>();

            // Unchanged is the correct outcome. A mapper that sanitised here would be doing
            // something the caller did not ask for and cannot see.
            Assert.Equal(payload, dest!.Email);
        }

        [Fact]
        public void AVeryLongValue_IsNeitherTruncatedNorRejected()
        {
            Mapper.ClearCache();
            var payload = new string('a', 1_000_000);

            var dest = new UntrustedIncoming { Email = payload }.MapTo<UntrustedAccountDto>();

            Assert.Equal(1_000_000, dest!.Email.Length);
        }

        // ---- Wrong types are dropped, not coerced and not thrown --------------------------------

        [Fact]
        public void ADictionaryValueOfTheWrongType_LeavesTheDestinationDefault()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?> { ["Balance"] = "not-a-number" };

            var entity = hostile.MapTo<UntrustedAccount>();

            // Not an exception, and not a coerced value: an attacker cannot use a type mismatch to
            // crash a request handler, and cannot smuggle a value through a loose conversion.
            Assert.Equal(0m, entity!.Balance);
        }

        [Fact]
        public void ADictionaryNullValue_ForAValueType_LeavesTheDestinationDefault()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?> { ["Balance"] = null };

            var entity = hostile.MapTo<UntrustedAccount>();

            Assert.Equal(0m, entity!.Balance);
        }

        [Fact]
        public void UnknownKeys_AreIgnoredRatherThanThrowing()
        {
            Mapper.ClearCache();

            var hostile = new Dictionary<string, object?>
            {
                ["Email"] = "user@example.com",
                ["NoSuchProperty"] = "whatever",
                [""] = "empty key",
            };

            var entity = hostile.MapTo<UntrustedAccount>();

            Assert.Equal("user@example.com", entity!.Email);
        }

        #region Types

        public class UntrustedAccount
        {
            public string Email { get; set; } = "";
            public bool IsAdmin { get; set; }
            public decimal Balance { get; set; }

            [IgnoreMap]
            public string InternalNote { get; set; } = "";
        }

        /// <summary>Only what a caller is allowed to set.</summary>
        public class UntrustedAccountDto
        {
            public string Email { get; set; } = "";
        }

        public class UntrustedIncoming
        {
            public string Email { get; set; } = "";
            public string InternalNote { get; set; } = "";
        }

        // A private property on a base class. Asking the derived type for its properties leaves
        // that one out, so the attribute on it was not seen and the member took the source value.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAPrivateMemberOfABaseClass_IsHonoured(string door)
        {
            var account = Through<CtorSignup, CtorDerived>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.False(account.WasAdmin());
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void Control_APrivateMemberOfABaseClassWithoutIgnoreMap_IsStillBound(string door)
        {
            var account = Through<CtorSignup, CtorOpenDerived>(door, Hostile())!;

            Assert.Equal("mallory", account.Name);
            Assert.True(account.WasAdmin());
        }

        // Reflection reports these defaults in another type than the parameter's: a boxed Int32 or
        // UInt32 for the first three, a Char and an Int64 for the last two. Unconverted, they could
        // not be handed to the constructor and the member was given zero where the declaration
        // says five, or the number of the letter.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAConstructorMember_LeavesADefaultReportedInAnotherType(string door)
        {
            var body = new CtorNativeSource { Name = "mallory", Limit = 99, Native = 99, Unsigned = 99, Score = 1, Ratio = 1 };

            var account = Through<CtorNativeSource, CtorNative>(door, body)!;

            Assert.Equal("mallory", account.Name);
            Assert.Equal(5L, account.Limit);
            Assert.Equal((nint)5, account.Native);
            Assert.Equal((nuint)5, account.Unsigned);
            Assert.Equal(97d, account.Score);
            Assert.Equal(5f, account.Ratio);
        }

        // The compiler stores [DefaultParameterValue(5)] on a decimal as an Int32, and decimal is
        // not a primitive, so the declared five was dropped and the ignored member got zero.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnADecimalConstructorMember_LeavesAnIntegerDefault(string door)
        {
            var body = new CtorPricedSource { Name = "mallory", Price = 99m, Fee = 99m };

            var priced = Through<CtorPricedSource, CtorPriced>(door, body)!;

            Assert.Equal("mallory", priced.Name);
            Assert.Equal(5m, priced.Price);
            Assert.Equal(2.5m, priced.Fee);
        }

        // A struct can declare a parameterless constructor. The dictionary door built the omitted
        // argument by calling it, so the ignored member held 7 there and 0 through the compiled
        // doors, and a constructor that throws failed the plan for a value it never needed.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAStructConstructorMember_LeavesTheZeroedDefaultWithoutCallingItsConstructor(string door)
        {
            var body = new CtorSeededSource { Name = "mallory", Seed = new CtorSeed { Number = 99 }, Fuse = new CtorFuse(99) };

            var seeded = Through<CtorSeededSource, CtorSeeded>(door, body)!;

            Assert.Equal("mallory", seeded.Name);
            Assert.Equal(0, seeded.Seed.Number);
            Assert.Equal(0, seeded.Fuse.Number);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void Control_AStructConstructorMemberWithoutIgnoreMap_IsStillBound(string door)
        {
            var body = new CtorSeededSource { Name = "mallory", Seed = new CtorSeed { Number = 99 }, Fuse = new CtorFuse(99) };

            var seeded = Through<CtorSeededSource, CtorSeededOpen>(door, body)!;

            Assert.Equal(99, seeded.Seed.Number);
        }

        // A limit, pinned so that it is a known one. The attribute is found through the property
        // named like the parameter. A constructor that takes admin and writes it to IsAdmin has no
        // property of that name, its body is not read, and the member is filled.
        [Theory]
        [MemberData(nameof(Doors))]
        public void IgnoreMap_OnAMemberTheConstructorFillsUnderAnotherName_IsNotSeen(string door)
        {
            var body = new CtorAliasSource { Name = "mallory", Admin = true };

            var account = Through<CtorAliasSource, CtorAlias>(door, body)!;

            Assert.Equal("mallory", account.Name);
            Assert.True(account.IsAdmin);
        }

        // ---- MapFrom on a member the constructor fills ------------------------------------------

        // Two public properties that differ only by case. The parameter is spelled like one of
        // them, and that one says where the value comes from, whichever is declared first.
        [Theory]
        [MemberData(nameof(Doors))]
        public void MapFrom_OnAConstructorMemberWithACaseTwin_IsReadFromTheOneSpelledLikeTheParameter(string door)
        {
            var body = new CtorTwinSource { Name = "mallory", Decoy = true, Verified = false };

            var built = Through<CtorTwinSource, CtorTwins>(door, body)!;

            Assert.Equal("mallory", built.Name);
            Assert.False(built.IsAdmin);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void Control_MapFrom_OnAConstructorMemberWithACaseTwin_BindsTheSourceItNames(string door)
        {
            var body = new CtorTwinSource { Name = "mallory", Decoy = false, Verified = true };

            var built = Through<CtorTwinSource, CtorTwins>(door, body)!;

            Assert.True(built.IsAdmin);
        }


        // The constructor paths chose the source member by the parameter's name and never read
        // [MapFrom] on the property behind it, so a record read IsAdmin from the source where a
        // class with the same attribute on a setter read Verified.
        [Theory]
        [MemberData(nameof(Doors))]
        public void MapFrom_OnAPositionalRecordMember_ReadsTheSourceItNames(string door)
        {
            var body = new CtorVerifiedSignup { Name = "mallory", IsAdmin = true, Verified = false };

            var built = Through<CtorVerifiedSignup, CtorMapFromRecord>(door, body)!;
            var set = Through<CtorVerifiedSignup, CtorMapFromClass>(door, body)!;

            Assert.Equal("mallory", built.Name);
            Assert.False(set.IsAdmin);
            Assert.False(built.IsAdmin);
        }

        // The other way round, so the case above is not passing because the member is left unbound.
        [Theory]
        [MemberData(nameof(Doors))]
        public void Control_MapFrom_OnAPositionalRecordMember_BindsTheSourceItNames(string door)
        {
            var body = new CtorVerifiedSignup { Name = "mallory", IsAdmin = false, Verified = true };

            var built = Through<CtorVerifiedSignup, CtorMapFromRecord>(door, body)!;
            var set = Through<CtorVerifiedSignup, CtorMapFromClass>(door, body)!;

            Assert.True(set.IsAdmin);
            Assert.True(built.IsAdmin);
        }

        // A [MapFrom] naming a member the source does not have. The compiled doors fall back to the
        // member's own name and the dictionary door does not, behind a setter and now behind a
        // constructor alike.
        [Theory]
        [InlineData("object", true)]
        [InlineData("typed", true)]
        [InlineData("instance", true)]
        [InlineData("dictionary", false)]
        public void MapFrom_NamingAMissingSource_OnAPositionalRecordMember_DoesWhatASetterDoes(string door, bool expected)
        {
            var built = Through<CtorSignup, CtorMapFromMissingRecord>(door, Hostile())!;
            var set = Through<CtorSignup, CtorMapFromMissingClass>(door, Hostile())!;

            Assert.Equal(expected, set.IsAdmin);
            Assert.Equal(expected, built.IsAdmin);
        }

        public enum CtorLevel { None, Basic, Admin }

        public class CtorSignup
        {
            public string Name { get; set; } = "";
            public bool IsAdmin { get; set; }
            public string Role { get; set; } = "";
            public bool Locked { get; set; }
            public CtorLevel Level { get; set; }
        }

        public record CtorAccount(string Name, [property: IgnoreMap] bool IsAdmin);

        public record CtorOpenAccount(string Name, bool IsAdmin);

        public class CtorLedger
        {
            public CtorLedger(string name, bool isAdmin) { Name = name; IsAdmin = isAdmin; }
            public string Name { get; }
            [IgnoreMap] public bool IsAdmin { get; }
        }

        public class CtorHidden
        {
            public CtorHidden(string name, bool isAdmin) { Name = name; IsAdmin = isAdmin; }
            public string Name { get; }
            [IgnoreMap] internal bool IsAdmin { get; }
        }

        public record CtorDefaulted(
            string Name,
            [property: IgnoreMap] string Role = "user",
            [property: IgnoreMap] bool Locked = true,
            [property: IgnoreMap] CtorLevel Level = CtorLevel.Basic);

        public record CtorNullable(string Name, [property: IgnoreMap] bool? IsAdmin);

        public record struct CtorStruct(string Name, [property: IgnoreMap] bool IsAdmin);

        public class CtorRequired
        {
            public required string Name { get; init; }
            [IgnoreMap] public required bool IsAdmin { get; init; }
        }

        public class CtorTeamSource { public List<CtorSignup> Members { get; set; } = new(); }

        public class CtorTeam { public List<CtorAccount> Members { get; set; } = new(); }

        public class CtorHiddenBase
        {
            protected CtorHiddenBase(bool isAdmin) { IsAdmin = isAdmin; }
            [IgnoreMap] private bool IsAdmin { get; }
            public bool WasAdmin() => IsAdmin;
        }

        public class CtorDerived : CtorHiddenBase
        {
            public CtorDerived(string name, bool isAdmin) : base(isAdmin) { Name = name; }
            public string Name { get; }
        }

        public class CtorOpenBase
        {
            protected CtorOpenBase(bool isAdmin) { IsAdmin = isAdmin; }
            private bool IsAdmin { get; }
            public bool WasAdmin() => IsAdmin;
        }

        public class CtorOpenDerived : CtorOpenBase
        {
            public CtorOpenDerived(string name, bool isAdmin) : base(isAdmin) { Name = name; }
            public string Name { get; }
        }

        public class CtorNativeSource
        {
            public string Name { get; set; } = "";
            public long Limit { get; set; }
            public nint Native { get; set; }
            public nuint Unsigned { get; set; }
            public double Score { get; set; }
            public float Ratio { get; set; }
        }

        public record CtorNative(
            string Name,
            [property: IgnoreMap][Optional, DefaultParameterValue(5)] long Limit,
            [property: IgnoreMap][Optional, DefaultParameterValue('a')] double Score,
            [property: IgnoreMap][Optional, DefaultParameterValue(5L)] float Ratio,
            [property: IgnoreMap] nint Native = 5,
            [property: IgnoreMap] nuint Unsigned = 5);

        public class CtorPricedSource
        {
            public string Name { get; set; } = "";
            public decimal Price { get; set; }
            public decimal Fee { get; set; }
        }

        public record CtorPriced(
            string Name,
            [property: IgnoreMap][Optional, DefaultParameterValue(5)] decimal Price,
            [property: IgnoreMap] decimal Fee = 2.5m);

        public struct CtorSeed
        {
            public CtorSeed() { Number = 7; }
            public int Number { get; set; }
        }

        public struct CtorFuse
        {
            public CtorFuse() => throw new InvalidOperationException("The parameterless constructor ran.");
            public CtorFuse(int number) { Number = number; }
            public int Number { get; set; }
        }

        public class CtorSeededSource
        {
            public string Name { get; set; } = "";
            public CtorSeed Seed { get; set; }
            public CtorFuse Fuse { get; set; }
        }

        public record CtorSeeded(string Name, [property: IgnoreMap] CtorSeed Seed, [property: IgnoreMap] CtorFuse Fuse);

        public record CtorSeededOpen(string Name, CtorSeed Seed);

        public class CtorAliasSource
        {
            public string Name { get; set; } = "";
            public bool Admin { get; set; }
        }

        public class CtorAlias
        {
            public CtorAlias(string name, bool admin) { Name = name; IsAdmin = admin; }
            public string Name { get; }
            [IgnoreMap] public bool IsAdmin { get; }
        }

        public class CtorVerifiedSignup
        {
            public string Name { get; set; } = "";
            public bool IsAdmin { get; set; }
            public bool Verified { get; set; }
        }

        public record CtorMapFromRecord(string Name, [property: MapFrom("Verified")] bool IsAdmin);

        public class CtorMapFromClass
        {
            public string Name { get; set; } = "";
            [MapFrom("Verified")] public bool IsAdmin { get; set; }
        }

        public class CtorTwinSource
        {
            public string Name { get; set; } = "";
            public bool Decoy { get; set; }
            public bool Verified { get; set; }
        }

        public class CtorTwins
        {
            public CtorTwins(string name, bool IsAdmin) { Name = name; this.IsAdmin = IsAdmin; }
            public string Name { get; }
            [MapFrom("Decoy")] public bool isAdmin { get; }
            [MapFrom("Verified")] public bool IsAdmin { get; }
        }

        public record CtorMapFromMissingRecord(string Name, [property: MapFrom("Missing")] bool IsAdmin);

        public class CtorMapFromMissingClass
        {
            public string Name { get; set; } = "";
            [MapFrom("Missing")] public bool IsAdmin { get; set; }
        }

        #endregion
    }
}
