using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle;
using Xunit;

// Every pair the conformance table covers. Declaring them here is what makes the generated lane
// exist; the runtime lane needs no declaration, which is the asymmetry the whole table is about.
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfFlat), typeof(Mapsicle.SourceGen.Tests.ConfFlatDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfKinds), typeof(Mapsicle.SourceGen.Tests.ConfKindsDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfNullable), typeof(Mapsicle.SourceGen.Tests.ConfNullableDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfDerived), typeof(Mapsicle.SourceGen.Tests.ConfDerivedDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfCasing), typeof(Mapsicle.SourceGen.Tests.ConfCasingDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfPartial), typeof(Mapsicle.SourceGen.Tests.ConfPartialDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfWiden), typeof(Mapsicle.SourceGen.Tests.ConfWidenDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfEnumText), typeof(Mapsicle.SourceGen.Tests.ConfEnumTextDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfCrossEnum), typeof(Mapsicle.SourceGen.Tests.ConfCrossEnumDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfStamp), typeof(Mapsicle.SourceGen.Tests.ConfStampDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfNest), typeof(Mapsicle.SourceGen.Tests.ConfNestDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfList), typeof(Mapsicle.SourceGen.Tests.ConfListDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfFlatten), typeof(Mapsicle.SourceGen.Tests.ConfFlattenDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfLift), typeof(Mapsicle.SourceGen.Tests.ConfLiftDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfCaseEnum), typeof(Mapsicle.SourceGen.Tests.ConfCaseEnumDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfControlled), typeof(Mapsicle.SourceGen.Tests.ConfControlledDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfCovariant), typeof(Mapsicle.SourceGen.Tests.ConfCovariantDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfShielded), typeof(Mapsicle.SourceGen.Tests.ConfShieldedDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfEnumFit), typeof(Mapsicle.SourceGen.Tests.ConfEnumFitDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfOwner), typeof(Mapsicle.SourceGen.Tests.ConfOwnerDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfKennel), typeof(Mapsicle.SourceGen.Tests.ConfKennelDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfTagged), typeof(Mapsicle.SourceGen.Tests.ConfTaggedDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfSeq), typeof(Mapsicle.SourceGen.Tests.ConfSeqDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.FaceArray), typeof(Mapsicle.SourceGen.Tests.FaceArrayDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.FaceImplArray), typeof(Mapsicle.SourceGen.Tests.FaceImplArrayDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfRoot), typeof(Mapsicle.SourceGen.Tests.ConfRootDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfLoopOwner), typeof(Mapsicle.SourceGen.Tests.ConfLoopOwnerDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LossyEnum), typeof(Mapsicle.SourceGen.Tests.LossyEnumDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LossyFloat), typeof(Mapsicle.SourceGen.Tests.LossyFloatDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.LossyDouble), typeof(Mapsicle.SourceGen.Tests.LossyDoubleDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.ConfOverridden), typeof(Mapsicle.SourceGen.Tests.ConfOverriddenDto))]
[assembly: MapsicleGenerate(typeof(Mapsicle.SourceGen.Tests.RecSignup), typeof(Mapsicle.SourceGen.Tests.RecAccount))]

namespace Mapsicle.SourceGen.Tests
{
    public enum ConfColour { Unset = 0, Teal = 1, Amber = 2 }

    public class ConfFlat { public int Id { get; set; } public string Name { get; set; } = ""; }
    public class ConfFlatDto { public int Id { get; set; } public string Name { get; set; } = ""; }

    public class ConfKinds
    {
        public int Count { get; set; }
        public long Ticks { get; set; }
        public decimal Total { get; set; }
        public double Ratio { get; set; }
        public bool Active { get; set; }
        public Guid Reference { get; set; }
        public DateTime Stamp { get; set; }
        public ConfColour Colour { get; set; }
        public string Text { get; set; } = "";
    }

    public class ConfKindsDto
    {
        public int Count { get; set; }
        public long Ticks { get; set; }
        public decimal Total { get; set; }
        public double Ratio { get; set; }
        public bool Active { get; set; }
        public Guid Reference { get; set; }
        public DateTime Stamp { get; set; }
        public ConfColour Colour { get; set; }
        public string Text { get; set; } = "";
    }

    public class ConfNullable { public int? Maybe { get; set; } public string? Words { get; set; } }
    public class ConfNullableDto { public int? Maybe { get; set; } public string? Words { get; set; } }

    public class ConfBase { public string Inherited { get; set; } = ""; }
    public class ConfDerived : ConfBase { public int Own { get; set; } }
    public class ConfDerivedDto { public string Inherited { get; set; } = ""; public int Own { get; set; } }

    public class ConfCasing { public string USERNAME { get; set; } = ""; public int id { get; set; } }
    public class ConfCasingDto { public string Username { get; set; } = ""; public int Id { get; set; } }

    public class ConfPartial { public int Kept { get; set; } public string Dropped { get; set; } = ""; }
    public class ConfPartialDto { public int Kept { get; set; } public string Absent { get; set; } = "not-mapped"; }


    // ---- shapes the emitter learned when it was widened -----------------------------------------

    public class ConfWiden { public int Amount { get; set; } public int? Maybe { get; set; } public short Small { get; set; } }
    public class ConfWidenDto { public long Amount { get; set; } public long? Maybe { get; set; } public decimal Small { get; set; } }

    public class ConfEnumText { public ConfColour Colour { get; set; } public ConfColour? Maybe { get; set; } }
    public class ConfEnumTextDto { public string Colour { get; set; } = ""; public string Maybe { get; set; } = ""; }

    // Amber sits at a different value in each, so a rule matching by value gives a number the
    // destination declares no member for and this row goes red.
    public enum ConfLeft { Unset = 0, Teal = 1, Amber = 7 }
    public enum ConfRight { Unset = 0, Amber = 2, Teal = 5 }
    public class ConfCrossEnum { public ConfLeft Colour { get; set; } public ConfLeft? Maybe { get; set; } }
    public class ConfCrossEnumDto { public ConfRight Colour { get; set; } public ConfRight? Maybe { get; set; } }

    // Small's byte backing fits an int. Narrowed goes from a long backing into an int backing,
    // so an undefined value cannot pass through and must come out as the default.
    public enum ConfWide : long { Unset = 0, Huge = 5_000_000_000 }
    public enum ConfSmall : byte { Unset = 0, One = 1 }
    public enum ConfNarrow { Unset = 0, Huge = 1 }
    public class ConfEnumFit { public ConfSmall Small { get; set; } public ConfWide Narrowed { get; set; } }
    public class ConfEnumFitDto { public int Small { get; set; } = -1; public ConfNarrow Narrowed { get; set; } = ConfNarrow.Huge; }

    // Each of these loses information, so the engine leaves it unmapped and the generator must
    // refuse the pair rather than emit a cast.
    public class LossyEnum { public ConfWide Value { get; set; } }
    public class LossyEnumDto { public int Value { get; set; } = -1; }
    public class LossyFloat { public int Value { get; set; } }
    public class LossyFloatDto { public float Value { get; set; } = -1; }
    public class LossyDouble { public long Value { get; set; } }
    public class LossyDoubleDto { public double Value { get; set; } = -1; }

    public class ConfStamp { public DateTime At { get; set; } public DateTime? Maybe { get; set; } }
    public class ConfStampDto { public DateTimeOffset At { get; set; } public DateTimeOffset? Maybe { get; set; } }

    public class ConfInner2 { public string City { get; set; } = ""; public ConfDeep? Deep { get; set; } }
    public class ConfDeep { public string Iso { get; set; } = ""; }
    public class ConfInner2Dto { public string City { get; set; } = ""; public ConfDeepDto? Deep { get; set; } }
    public class ConfDeepDto { public string Iso { get; set; } = ""; }
    public class ConfNest { public ConfInner2? Inner { get; set; } }
    public class ConfNestDto { public ConfInner2Dto? Inner { get; set; } }

    public class ConfItem { public string Sku { get; set; } = ""; public int Qty { get; set; } }
    public class ConfItemDto { public string Sku { get; set; } = ""; public int Qty { get; set; } }
    public class ConfList { public List<ConfItem> Items { get; set; } = new(); public int[] Numbers { get; set; } = System.Array.Empty<int>(); }
    public class ConfListDto { public List<ConfItemDto> Items { get; set; } = new(); public List<int> Numbers { get; set; } = new(); }

    public class ConfFlatten { public ConfInner2? Inner { get; set; } }
    public class ConfFlattenDto { public string InnerCity { get; set; } = ""; public string InnerDeepIso { get; set; } = ""; }

    // A flattened leaf needing the nullable lift. The emitter's leaf test was narrower than the
    // engine's, so it found no path, and a missing path is a silent skip rather than a refusal: the
    // member came back null while the engine filled it.
    public class ConfLiftInner { public int Count { get; set; } }
    public class ConfLift { public ConfLiftInner Inner { get; set; } = new(); }
    public class ConfLiftDto { public int? InnerCount { get; set; } }

    // Two destination names differing only by case. The engine matches against Enum.GetNames, which
    // is ordered by value; the emitter took declaration order and picked the other member.
    public enum ConfCaseFrom { None = 0, Bravo = 9 }
    public enum ConfCaseTo { None = 0, BRAVO = 2, Bravo = 1 }
    public class ConfCaseEnum { public ConfCaseFrom Value { get; set; } }
    public class ConfCaseEnumDto { public ConfCaseTo Value { get; set; } }

    // The two attributes that are controls rather than conventions. Section 6 says [IgnoreMap] is
    // honoured on every entry point, and the generated one is the fastest entry point, so it is the
    // one most worth pinning.
    public class ConfControlled
    {
        public int Id { get; set; }
        public bool IsAdmin { get; set; }
        public string Actual { get; set; } = "";
        public string Decoy { get; set; } = "";
    }

    public class ConfControlledDto
    {
        public int Id { get; set; }
        [IgnoreMap] public bool IsAdmin { get; set; }
        [MapFrom("Actual")] public string Decoy { get; set; } = "";
    }

    // The same two controls, written on a virtual property the destination overrides. Reflection
    // reports an attribute on the overridden property and a symbol's own attribute list does not,
    // so the engine honoured both and the emitter dropped both: IsAdmin was copied, and Decoy was
    // read from the decoy.
    public class ConfOverridden
    {
        public string Name { get; set; } = "";
        public bool IsAdmin { get; set; }
        public string Actual { get; set; } = "";
        public string Decoy { get; set; } = "";
    }

    public class ConfOverriddenBase
    {
        [IgnoreMap] public virtual bool IsAdmin { get; set; }
        [MapFrom("Actual")] public virtual string Decoy { get; set; } = "";
    }

    public class ConfOverriddenDto : ConfOverriddenBase
    {
        public string Name { get; set; } = "";
        public override bool IsAdmin { get; set; }
        public override string Decoy { get; set; } = "";
    }

    // A destination built through its constructor. The generator has no constructor path and
    // refuses the pair, so the declaration maps through the engine, and the engine matched the
    // parameter to the source by name without reading [IgnoreMap].
    public class RecSignup { public string Name { get; set; } = ""; public bool IsAdmin { get; set; } }
    public record RecAccount(string Name, [property: IgnoreMap] bool IsAdmin);

    // A collection whose element type is assignable but not identical. The emitter passed the
    // element straight through, so the generated lane handed back the source instances: mutating the
    // DTO mutated the entity, and the runtime type leaked through a contract that said the base.
    public class ConfAnimal { public string Name { get; set; } = ""; }
    public class ConfDog : ConfAnimal { public string Breed { get; set; } = ""; }
    public class ConfCovariant { public List<ConfDog> Pets { get; set; } = new(); }
    public class ConfCovariantDto { public List<ConfAnimal> Pets { get; set; } = new(); }

    // [IgnoreMap] on the two shapes the emitter otherwise refuses: a getter-only collection, and a
    // property whose only source is a public field. The engine filled and copied both regardless, so
    // the refused pair fell back to a lane that leaked, and the generator now skips them as the
    // engine does.
    public class ConfShielded
    {
        public int Id { get; set; }
        public List<string> Roles { get; set; } = new();
        public bool IsAdmin;
    }

    public class ConfShieldedDto
    {
        public int Id { get; set; }
        [IgnoreMap] public List<string> Roles { get; } = new();
        [IgnoreMap] public bool IsAdmin { get; set; }
    }

    // A member or an element declared as the base and holding a derived instance. The engine maps
    // by the runtime type, so the derived members arrive. The emitter planned the declared type and
    // left them at their defaults.
    public class ConfPet { public string Name { get; set; } = ""; }
    public class ConfCollie : ConfPet { public string Breed { get; set; } = ""; }
    public class ConfPetDto { public string Name { get; set; } = ""; public string Breed { get; set; } = ""; }
    public class ConfOwner { public ConfPet? Pet { get; set; } }
    public class ConfOwnerDto { public ConfPetDto? Pet { get; set; } }
    public class ConfKennel { public List<ConfPet> Pets { get; set; } = new(); public ConfPet[] Boarders { get; set; } = System.Array.Empty<ConfPet>(); }
    public class ConfKennelDto { public List<ConfPetDto> Pets { get; set; } = new(); public List<ConfPetDto> Boarders { get; set; } = new(); }

    // An array into a list of the same element type. The engine builds a new element for each one,
    // and the emitter put the source instances in the list.
    public class ConfSeq { public List<ConfItem> A { get; set; } = new(); public List<ConfItem> B { get; set; } = new(); public List<ConfItem> C { get; set; } = new(); public List<ConfItem> D { get; set; } = new(); public List<ConfItem> E { get; set; } = new(); public ConfItem[] F { get; set; } = System.Array.Empty<ConfItem>(); }
    public class ConfSeqDto
    {
        public IList<ConfItemDto>? A { get; set; }
        public ICollection<ConfItemDto>? B { get; set; }
        public IEnumerable<ConfItemDto>? C { get; set; }
        public IReadOnlyList<ConfItemDto>? D { get; set; }
        public System.Collections.Immutable.ImmutableList<ConfItemDto>? E { get; set; }
        public IReadOnlyCollection<ConfItemDto>? F { get; set; }
    }

    public class ConfTag { public string Label { get; set; } = ""; }
    public class ConfTagged { public ConfTag[] Tags { get; set; } = System.Array.Empty<ConfTag>(); }
    public class ConfTaggedDto { public List<ConfTag> Tags { get; set; } = new(); }

    // Elements typed as an interface. The engine cannot construct one and leaves each element
    // null, where the emitter put the source instance in the list. Named outside the Conf prefix
    // because the pairs are refused, as the Lossy ones are.
    public interface IFaceNamed { string Label { get; set; } }
    public class FaceNamed : IFaceNamed { public string Label { get; set; } = ""; }
    public class FaceArray { public IFaceNamed[] Items { get; set; } = System.Array.Empty<IFaceNamed>(); }
    public class FaceArrayDto { public List<IFaceNamed> Items { get; set; } = new(); }
    public class FaceImplArray { public FaceNamed[] Items { get; set; } = System.Array.Empty<FaceNamed>(); }
    public class FaceImplArrayDto { public List<IFaceNamed> Items { get; set; } = new(); }

    // A cycle the declared types do not have and a derived type adds. The planner sees no cycle,
    // so the pair is generated, and the data can still loop.
    public class ConfLoopPet { public string Name { get; set; } = ""; }
    public class ConfLoopBack : ConfLoopPet { public ConfLoopOwner? Owner { get; set; } }
    public class ConfLoopOwner { public ConfLoopPet? Pet { get; set; } }
    public class ConfLoopPetDto { public string Name { get; set; } = ""; public ConfLoopOwnerDto? Owner { get; set; } }
    public class ConfLoopOwnerDto { public ConfLoopPetDto? Pet { get; set; } }

    // The declared pair itself, reached through a variable typed as the base.
    public class ConfRoot { public string Name { get; set; } = ""; }
    public class ConfRootSpecial : ConfRoot { public string Extra { get; set; } = ""; }
    public class ConfRootDto { public string Name { get; set; } = ""; public string Extra { get; set; } = ""; }

    /// <summary>
    /// One table of cases, run through the runtime lane and the generated lane, asserting they agree.
    /// </summary>
    /// <remarks>
    /// The generator is a second implementation of the conversion rules, which is the one thing
    /// CONTRIBUTING says must exist once. That exception is only affordable if the two are proven to
    /// agree rather than assumed to, because this project has already shipped drift twice: it is why
    /// PropertyConversion exists, and 2.0.0 found two more entry points that had quietly stopped
    /// matching it.
    ///
    /// The oracle is an instance mapper. <c>MapperFactory.Create()</c> keeps its own caches and never
    /// consults a generated registration, so it always compiles an expression tree, while the static
    /// door for a declared pair always invokes generated code. Two lanes, same input, no mocking.
    ///
    /// The refusal cases matter as much as the agreements. A shape the generator declines has to keep
    /// working through the engine, or "opt in per pair" is not true.
    /// </remarks>
    [Collection("SourceGenRegistry")]
    public class LaneConformanceTests
    {
        /// <summary>Maps the same source both ways and asserts the results match member by member.</summary>
        private static void LanesAgree<TSource, TDest>(TSource source, params Func<TDest, object?>[] reads)
            where TSource : class
            where TDest : class
        {
            var generated = ((object)source).MapTo<TDest>();

            using var runtime = MapperFactory.Create();
            var interpreted = runtime.MapTo<TDest>(source);

            Assert.NotNull(generated);
            Assert.NotNull(interpreted);

            var disagreements = new List<string>();
            for (var i = 0; i < reads.Length; i++)
            {
                var g = reads[i](generated!);
                var r = reads[i](interpreted!);
                if (!Equals(g, r))
                {
                    disagreements.Add($"  member {i}: generated={Show(g)} runtime={Show(r)}");
                }
            }

            Assert.True(disagreements.Count == 0,
                $"{typeof(TSource).Name} into {typeof(TDest).Name}: the lanes disagree.\n"
                + string.Join("\n", disagreements));
        }

        private static string Show(object? value) => value switch
        {
            null => "null",
            string s => $"\"{s}\"",
            _ => value.ToString() ?? "null",
        };

        [Fact]
        public void AFlatPairAgrees() =>
            LanesAgree<ConfFlat, ConfFlatDto>(
                new ConfFlat { Id = 7, Name = "Ada" },
                d => d.Id, d => d.Name);

        [Fact]
        public void EveryPrimitiveKindAgrees() =>
            LanesAgree<ConfKinds, ConfKindsDto>(
                new ConfKinds
                {
                    Count = 42,
                    Ticks = 9_000_000_000L,
                    Total = 19.99m,
                    Ratio = 0.5d,
                    Active = true,
                    Reference = Guid.Parse("2f1c4a8e-0000-4000-8000-000000000001"),
                    Stamp = new DateTime(2026, 8, 31, 10, 0, 0, DateTimeKind.Utc),
                    Colour = ConfColour.Amber,
                    Text = "text",
                },
                d => d.Count, d => d.Ticks, d => d.Total, d => d.Ratio,
                d => d.Active, d => d.Reference, d => d.Stamp, d => d.Colour, d => d.Text);

        [Fact]
        public void NullablesWithValuesAgree() =>
            LanesAgree<ConfNullable, ConfNullableDto>(
                new ConfNullable { Maybe = 3, Words = "here" },
                d => d.Maybe, d => d.Words);

        [Fact]
        public void NullablesWithoutValuesAgree() =>
            LanesAgree<ConfNullable, ConfNullableDto>(
                new ConfNullable { Maybe = null, Words = null },
                d => d.Maybe, d => d.Words);

        [Fact]
        public void DefaultValuesAgree() =>
            LanesAgree<ConfKinds, ConfKindsDto>(
                new ConfKinds(),
                d => d.Count, d => d.Ticks, d => d.Total, d => d.Ratio,
                d => d.Active, d => d.Reference, d => d.Stamp, d => d.Colour, d => d.Text);

        [Fact]
        public void AnInheritedMemberAgrees() =>
            LanesAgree<ConfDerived, ConfDerivedDto>(
                new ConfDerived { Inherited = "from base", Own = 5 },
                d => d.Inherited, d => d.Own);

        [Fact]
        public void NameMatchingIgnoresCaseInBothLanes() =>
            LanesAgree<ConfCasing, ConfCasingDto>(
                new ConfCasing { USERNAME = "ada", id = 9 },
                d => d.Username, d => d.Id);

        [Fact]
        public void AMemberWithNoSourceIsLeftAloneInBothLanes() =>
            LanesAgree<ConfPartial, ConfPartialDto>(
                new ConfPartial { Kept = 4, Dropped = "ignored" },
                d => d.Kept, d => d.Absent);

        [Fact]
        public void AnEmptyStringAgrees() =>
            LanesAgree<ConfFlat, ConfFlatDto>(
                new ConfFlat { Id = 0, Name = "" },
                d => d.Id, d => d.Name);


        // ---- the widened rules -------------------------------------------------------------------

        [Fact]
        public void WideningAgrees() =>
            LanesAgree<ConfWiden, ConfWidenDto>(
                new ConfWiden { Amount = 7, Maybe = 3, Small = 5 },
                d => d.Amount, d => d.Maybe, d => d.Small);

        [Fact]
        public void WideningANullNullableAgrees() =>
            LanesAgree<ConfWiden, ConfWidenDto>(
                new ConfWiden { Amount = 0, Maybe = null, Small = 0 },
                d => d.Amount, d => d.Maybe, d => d.Small);

        [Fact]
        public void AnEnumIntoAStringAgrees() =>
            LanesAgree<ConfEnumText, ConfEnumTextDto>(
                new ConfEnumText { Colour = ConfColour.Amber, Maybe = ConfColour.Teal },
                d => d.Colour, d => d.Maybe);

        [Fact]
        public void ANullEnumIntoAStringAgrees() =>
            LanesAgree<ConfEnumText, ConfEnumTextDto>(
                new ConfEnumText { Colour = ConfColour.Unset, Maybe = null },
                d => d.Colour, d => d.Maybe);

        [Fact]
        public void AnEnumIntoADifferentEnumAgrees() =>
            LanesAgree<ConfCrossEnum, ConfCrossEnumDto>(
                new ConfCrossEnum { Colour = ConfLeft.Amber, Maybe = ConfLeft.Teal },
                d => d.Colour, d => d.Maybe);

        [Fact]
        public void AnUndefinedCrossEnumValueAgrees() =>
            LanesAgree<ConfCrossEnum, ConfCrossEnumDto>(
                new ConfCrossEnum { Colour = (ConfLeft)99, Maybe = (ConfLeft)42 },
                d => d.Colour, d => d.Maybe);

        [Fact]
        public void AnEnumThatFitsAgrees() =>
            LanesAgree<ConfEnumFit, ConfEnumFitDto>(
                new ConfEnumFit { Small = ConfSmall.One, Narrowed = (ConfWide)6_000_000_000 },
                d => d.Small, d => d.Narrowed);

        [Fact]
        public void ANarrowedUndefinedEnumComesOutAsTheDefault()
        {
            var dto = ((object)new ConfEnumFit { Small = ConfSmall.One, Narrowed = (ConfWide)6_000_000_000 }).MapTo<ConfEnumFitDto>();

            Assert.Equal(1, dto!.Small);
            Assert.Equal(ConfNarrow.Unset, dto.Narrowed);
        }

        [Fact]
        public void LossyPairsAreRefusedAndLeftUnmapped()
        {
            var registry = typeof(Mapper)
                .GetField("_generatedPairs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                !.GetValue(null)!;
            var keys = ((System.Collections.IEnumerable)registry.GetType().GetProperty("Keys")!.GetValue(registry)!)
                .Cast<object>()
                .Select(k => k.ToString() ?? "")
                .ToArray();

            // The generator cast these, while the engine refuses them, so the lanes returned
            // different numbers for 5_000_000_000 as an enum, 16_777_217 and 2^53 + 1.
            foreach (var name in new[] { nameof(LossyEnum), nameof(LossyFloat), nameof(LossyDouble) })
            {
                Assert.DoesNotContain(keys, k => k.Contains(name + ",", StringComparison.Ordinal) || k.Contains(name + ")", StringComparison.Ordinal));
            }

            Assert.Equal(-1, ((object)new LossyEnum { Value = ConfWide.Huge }).MapTo<LossyEnumDto>()!.Value);
            Assert.Equal(-1f, ((object)new LossyFloat { Value = 16_777_217 }).MapTo<LossyFloatDto>()!.Value);
            Assert.Equal(-1d, ((object)new LossyDouble { Value = 9_007_199_254_740_993 }).MapTo<LossyDoubleDto>()!.Value);
        }

        [Fact]
        public void ANullCrossEnumAgrees() =>
            LanesAgree<ConfCrossEnum, ConfCrossEnumDto>(
                new ConfCrossEnum { Colour = ConfLeft.Unset, Maybe = null },
                d => d.Colour, d => d.Maybe);

        [Fact]
        public void ADateTimeIntoAnOffsetAgrees() =>
            LanesAgree<ConfStamp, ConfStampDto>(
                new ConfStamp
                {
                    At = new DateTime(2026, 8, 31, 10, 0, 0, DateTimeKind.Utc),
                    Maybe = new DateTime(2026, 9, 1, 11, 0, 0, DateTimeKind.Utc),
                },
                d => d.At, d => d.Maybe);

        [Fact]
        public void ANullDateTimeIntoAnOffsetAgrees() =>
            LanesAgree<ConfStamp, ConfStampDto>(
                new ConfStamp { At = default, Maybe = null },
                d => d.At, d => d.Maybe);

        [Fact]
        public void ANestedObjectAgrees() =>
            LanesAgree<ConfNest, ConfNestDto>(
                new ConfNest { Inner = new ConfInner2 { City = "Cebu", Deep = new ConfDeep { Iso = "PH" } } },
                d => d.Inner!.City, d => d.Inner!.Deep!.Iso);

        [Fact]
        public void ANullNestedObjectAgrees() =>
            LanesAgree<ConfNest, ConfNestDto>(new ConfNest { Inner = null }, d => d.Inner);

        [Fact]
        public void ANestedObjectWithANullChildAgrees() =>
            LanesAgree<ConfNest, ConfNestDto>(
                new ConfNest { Inner = new ConfInner2 { City = "Cebu", Deep = null } },
                d => d.Inner!.City, d => d.Inner!.Deep);

        [Fact]
        public void ACollectionAgrees() =>
            LanesAgree<ConfList, ConfListDto>(
                new ConfList
                {
                    Items = { new ConfItem { Sku = "a", Qty = 1 }, new ConfItem { Sku = "b", Qty = 2 } },
                    Numbers = new[] { 3, 4, 5 },
                },
                d => d.Items.Count, d => d.Items[0].Sku, d => d.Items[1].Qty,
                d => d.Numbers.Count, d => d.Numbers[2]);

        [Fact]
        public void AnEmptyCollectionAgrees() =>
            LanesAgree<ConfList, ConfListDto>(
                new ConfList(), d => d.Items.Count, d => d.Numbers.Count);

        [Fact]
        public void FlatteningAgrees() =>
            LanesAgree<ConfFlatten, ConfFlattenDto>(
                new ConfFlatten { Inner = new ConfInner2 { City = "Cebu", Deep = new ConfDeep { Iso = "PH" } } },
                d => d.InnerCity, d => d.InnerDeepIso);

        [Fact]
        public void FlatteningThroughANullIntermediateAgrees() =>
            // The one most likely to drift: the engine yields the destination default rather than
            // throwing, and generated code has to write that guard out by hand at every hop.
            LanesAgree<ConfFlatten, ConfFlattenDto>(
                new ConfFlatten { Inner = null }, d => d.InnerCity, d => d.InnerDeepIso);

        [Fact]
        public void FlatteningThroughAPartiallyNullPathAgrees() =>
            LanesAgree<ConfFlatten, ConfFlattenDto>(
                new ConfFlatten { Inner = new ConfInner2 { City = "Cebu", Deep = null } },
                d => d.InnerCity, d => d.InnerDeepIso);

        [Fact]
        public void AFlattenedLeafNeedingTheNullableLiftAgrees() =>
            LanesAgree<ConfLift, ConfLiftDto>(
                new ConfLift { Inner = new ConfLiftInner { Count = 42 } }, d => d.InnerCount);

        [Fact]
        public void ADestinationEnumWithCaseDifferingNamesAgrees() =>
            LanesAgree<ConfCaseEnum, ConfCaseEnumDto>(
                new ConfCaseEnum { Value = ConfCaseFrom.Bravo }, d => d.Value);

        [Fact]
        public void IgnoreMapAndMapFromAgree() =>
            // A privilege escalation if the generated lane regresses: IsAdmin arrives true from a
            // request body the engine would have refused, on every call site, process-wide, because
            // the module initializer registers the pair before user code runs.
            LanesAgree<ConfControlled, ConfControlledDto>(
                new ConfControlled { Id = 4, IsAdmin = true, Actual = "real", Decoy = "decoy" },
                d => d.Id, d => d.IsAdmin, d => d.Decoy);

        [Fact]
        public void AnIgnoreMapInheritedByAnOverrideAgrees()
        {
            var source = new ConfOverridden { Name = "mallory", IsAdmin = true, Actual = "real", Decoy = "decoy" };

            LanesAgree<ConfOverridden, ConfOverriddenDto>(source, d => d.Name, d => d.IsAdmin);

            // Agreement alone passes when both lanes leak, so the values are pinned as well.
            var generated = ((object)source).MapTo<ConfOverriddenDto>()!;
            Assert.Equal("mallory", generated.Name);
            Assert.False(generated.IsAdmin);
        }

        [Fact]
        public void AMapFromInheritedByAnOverrideAgrees()
        {
            var source = new ConfOverridden { Name = "mallory", IsAdmin = true, Actual = "real", Decoy = "decoy" };

            LanesAgree<ConfOverridden, ConfOverriddenDto>(source, d => d.Decoy);

            Assert.Equal("real", ((object)source).MapTo<ConfOverriddenDto>()!.Decoy);
        }

        [Fact]
        public void ADeclaredPairBuiltThroughAConstructorIsRefusedAndStillHonoursIgnoreMap()
        {
            var registry = typeof(Mapper)
                .GetField("_generatedPairs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                !.GetValue(null)!;
            var keys = ((System.Collections.IEnumerable)registry.GetType().GetProperty("Keys")!.GetValue(registry)!)
                .Cast<object>()
                .Select(k => k.ToString() ?? "")
                .ToArray();

            // If the generator learns to call a constructor this goes red, and whoever teaches it
            // has to teach it [IgnoreMap] on a constructor parameter in the same change.
            Assert.DoesNotContain(keys, k => k.Contains(nameof(RecSignup), StringComparison.Ordinal));

            var source = new RecSignup { Name = "mallory", IsAdmin = true };

            var untyped = ((object)source).MapTo<RecAccount>()!;
            Assert.Equal("mallory", untyped.Name);
            Assert.False(untyped.IsAdmin);

            var typed = source.MapTo<RecSignup, RecAccount>()!;
            Assert.Equal("mallory", typed.Name);
            Assert.False(typed.IsAdmin);
        }

        [Fact]
        public void IgnoreMapOnAGetterOnlyCollectionAndAFieldSourcedMemberAgrees()
        {
            var source = new ConfShielded { Id = 9, Roles = { "admin" }, IsAdmin = true };

            LanesAgree<ConfShielded, ConfShieldedDto>(source, d => d.Id, d => d.IsAdmin, d => d.Roles.Count);

            // Agreement alone passes when both lanes leak, so the values are pinned as well.
            var generated = ((object)source).MapTo<ConfShieldedDto>()!;
            Assert.Equal(9, generated.Id);
            Assert.False(generated.IsAdmin);
            Assert.Empty(generated.Roles);
        }

        [Fact]
        public void ACollectionOfAssignableElementsCopiesRatherThanAliases()
        {
            var source = new ConfCovariant { Pets = { new ConfDog { Name = "Rex", Breed = "collie" } } };

            var generated = ((object)source).MapTo<ConfCovariantDto>();

            using var runtime = MapperFactory.Create();
            var interpreted = runtime.MapTo<ConfCovariantDto>(source);

            // Both lanes must build a new element rather than hand back the source instance, and the
            // runtime type must be the declared one.
            Assert.False(ReferenceEquals(generated!.Pets[0], source.Pets[0]), "the generated lane aliased the source element");
            Assert.False(ReferenceEquals(interpreted!.Pets[0], source.Pets[0]), "the engine aliased the source element");
            Assert.Equal(typeof(ConfAnimal), generated.Pets[0].GetType());
            Assert.Equal(interpreted.Pets[0].GetType(), generated.Pets[0].GetType());
            Assert.Equal(interpreted.Pets[0].Name, generated.Pets[0].Name);
        }

        [Fact]
        public void ANestedMemberHoldingADerivedInstanceAgrees() =>
            LanesAgree<ConfOwner, ConfOwnerDto>(
                new ConfOwner { Pet = new ConfCollie { Name = "Rex", Breed = "collie" } },
                d => d.Pet!.Name, d => d.Pet!.Breed);

        [Fact]
        public void ANestedMemberHoldingTheDeclaredTypeAgrees() =>
            LanesAgree<ConfOwner, ConfOwnerDto>(
                new ConfOwner { Pet = new ConfPet { Name = "Rex" } },
                d => d.Pet!.Name, d => d.Pet!.Breed);

        [Fact]
        public void ANullNestedMemberOfAnOpenTypeAgrees() =>
            LanesAgree<ConfOwner, ConfOwnerDto>(new ConfOwner { Pet = null }, d => d.Pet);

        [Fact]
        public void CollectionElementsHoldingDerivedInstancesAgree() =>
            LanesAgree<ConfKennel, ConfKennelDto>(
                new ConfKennel
                {
                    Pets = { new ConfPet { Name = "Tom" }, new ConfCollie { Name = "Rex", Breed = "collie" } },
                    Boarders = new ConfPet[] { new ConfCollie { Name = "Fly", Breed = "border" }, new ConfPet { Name = "Sam" } },
                },
                d => d.Pets.Count, d => d.Pets[0].Name, d => d.Pets[0].Breed, d => d.Pets[1].Name, d => d.Pets[1].Breed,
                d => d.Boarders.Count, d => d.Boarders[0].Name, d => d.Boarders[0].Breed, d => d.Boarders[1].Breed);

        [Fact]
        public void AnArrayIntoAListOfTheSameElementCopiesInBothLanes()
        {
            var source = new ConfTagged { Tags = new[] { new ConfTag { Label = "a" }, new ConfTag { Label = "b" } } };

            var generated = ((object)source).MapTo<ConfTaggedDto>();

            using var runtime = MapperFactory.Create();
            var interpreted = runtime.MapTo<ConfTaggedDto>(source);

            Assert.False(ReferenceEquals(interpreted!.Tags[0], source.Tags[0]), "the engine aliased the source element");
            Assert.False(ReferenceEquals(generated!.Tags[0], source.Tags[0]), "the generated lane aliased the source element");
            Assert.Equal(new[] { "a", "b" }, generated.Tags.Select(t => t.Label).ToArray());
            Assert.Equal(new[] { "a", "b" }, interpreted.Tags.Select(t => t.Label).ToArray());
        }

        [Fact]
        public void InterfaceElementPairsAreRefusedAndMapAsTheEngineDoes()
        {
            var registry = typeof(Mapper)
                .GetField("_generatedPairs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                !.GetValue(null)!;
            var keys = ((System.Collections.IEnumerable)registry.GetType().GetProperty("Keys")!.GetValue(registry)!)
                .Cast<object>()
                .Select(k => k.ToString() ?? "")
                .ToArray();

            foreach (var name in new[] { nameof(FaceArray), nameof(FaceImplArray) })
            {
                Assert.DoesNotContain(keys, k => k.Contains(name + ",", StringComparison.Ordinal) || k.Contains(name + ")", StringComparison.Ordinal));
            }

            var one = new FaceNamed { Label = "a" };
            using var runtime = MapperFactory.Create();

            var faces = new FaceArray { Items = new IFaceNamed[] { one } };
            Assert.Equal(new IFaceNamed?[] { null }, runtime.MapTo<FaceArrayDto>(faces)!.Items);
            Assert.Equal(new IFaceNamed?[] { null }, ((object)faces).MapTo<FaceArrayDto>()!.Items);

            var impls = new FaceImplArray { Items = new[] { one } };
            Assert.Equal(new IFaceNamed?[] { null }, runtime.MapTo<FaceImplArrayDto>(impls)!.Items);
            Assert.Equal(new IFaceNamed?[] { null }, ((object)impls).MapTo<FaceImplArrayDto>()!.Items);
        }

        [Fact]
        public void ADerivedInstanceBehindTheDeclaredTypeAgrees()
        {
            ConfRoot source = new ConfRootSpecial { Name = "n", Extra = "x" };

            // Bound at compile time to the generated extension for ConfRoot, which is the door the
            // declared type opens. The registry door is keyed by runtime type and never sees this.
            var generated = source.MapTo<ConfRootDto>();

            using var runtime = MapperFactory.Create();
            var interpreted = runtime.MapTo<ConfRootDto>(source);

            Assert.Equal("x", interpreted!.Extra);
            Assert.Equal("n", generated!.Name);
            Assert.Equal(interpreted.Extra, generated.Extra);
        }

        [Fact]
        public void ACycleThroughADerivedInstanceEndsInBothLanes()
        {
            var owner = new ConfLoopOwner();
            owner.Pet = new ConfLoopBack { Name = "Rex", Owner = owner };

            var generated = ((object)owner).MapTo<ConfLoopOwnerDto>();

            using var runtime = MapperFactory.Create();
            var interpreted = runtime.MapTo<ConfLoopOwnerDto>(owner);

            // Both lanes stop where the pet points back at the owner being mapped, and leave that
            // member null, instead of expanding the cycle down to MaxDepth.
            Assert.Equal(1, Depth(interpreted));
            Assert.Equal(1, Depth(generated));
            Assert.Equal("Rex", generated!.Pet!.Name);
            Assert.Equal("Rex", interpreted!.Pet!.Name);
            Assert.Null(generated.Pet.Owner);
            Assert.Null(interpreted.Pet.Owner);

            static int Depth(ConfLoopOwnerDto? dto)
            {
                var depth = 0;
                for (var current = dto; current is not null; current = current.Pet?.Owner) depth++;
                return depth;
            }
        }

        [Fact]
        public void TheGeneratedLaneDoesNotReadPreserveReferences()
        {
            // The table above runs with the setting off. On, a generated pair is still never
            // shared: through the object door the pet's reference back to the owner stays null,
            // as it does off. The derived pet is not a generated pair, so the core maps it, and
            // the core reads the setting: through the extension, where the pet's map is the
            // outermost core call, the pet is shared and the owner it leads to is a second copy.
            // The factory with the setting on is there to show the difference.
            var owner = new ConfLoopOwner();
            owner.Pet = new ConfLoopBack { Name = "Rex", Owner = owner };
            var saved = Mapper.PreserveReferences;
            Mapper.PreserveReferences = true;
            try
            {
                var generated = ((object)owner).MapTo<ConfLoopOwnerDto>();
                var typed = owner.MapTo<ConfLoopOwnerDto>();
                using var runtime = MapperFactory.Create(new MapperOptions { PreserveReferences = true });
                var interpreted = runtime.MapTo<ConfLoopOwnerDto>(owner);

                Assert.Equal("Rex", generated!.Pet!.Name);
                Assert.Null(generated.Pet.Owner);
                Assert.NotSame(typed, typed!.Pet!.Owner);
                Assert.Same(typed.Pet, typed.Pet.Owner!.Pet);
                Assert.Same(interpreted, interpreted!.Pet!.Owner);
            }
            finally
            {
                Mapper.PreserveReferences = saved;
            }
        }

        [Fact]
        public void TheDeclaredTypeItselfStillMapsThroughTheExtension()
        {
            var generated = new ConfRoot { Name = "n" }.MapTo<ConfRootDto>();

            Assert.Equal("n", generated!.Name);
            Assert.Equal("", generated.Extra);
        }

        // ---- refusals ---------------------------------------------------------------------------

        public class ConfInner { public string City { get; set; } = ""; }
        public class ConfInnerDto { public string City { get; set; } = ""; }
        public class ConfNested { public ConfInner? Inner { get; set; } }
        public class ConfNestedDto { public ConfInnerDto? Inner { get; set; } }

        [Fact]
        public void AnUndeclaredPairStillMapsThroughTheEngine()
        {
            // The property that makes the attribute safe to add or leave off: a pair nobody declared
            // is untouched, and the call site is the same either way. Widening and nesting are both
            // emitted rules now, so this pair is undeclared rather than refused.
            var dto = ((object)new ConfNested { Inner = new ConfInner { City = "Cebu" } }).MapTo<ConfNestedDto>();

            Assert.Equal("Cebu", dto!.Inner?.City);
        }

        [Fact]
        public void CollectionInterfaceDestinationsAgree()
        {
            var items = new List<ConfItem> { new() { Sku = "a", Qty = 1 }, new() { Sku = "b", Qty = 2 } };
            var source = new ConfSeq { A = items, B = items, C = items, D = items, E = items, F = items.ToArray() };

            LanesAgree<ConfSeq, ConfSeqDto>(
                source,
                d => string.Join(",", d.A!.Select(i => i.Sku + i.Qty)),
                d => string.Join(",", d.B!.Select(i => i.Sku + i.Qty)),
                d => string.Join(",", d.C!.Select(i => i.Sku + i.Qty)),
                d => string.Join(",", d.D!.Select(i => i.Sku + i.Qty)),
                d => string.Join(",", d.E!.Select(i => i.Sku + i.Qty)),
                d => string.Join(",", d.F!.Select(i => i.Sku + i.Qty)));

            var dto = ((object)source).MapTo<ConfSeqDto>()!;
            Assert.Equal(2, dto.D!.Count);
            Assert.Equal(2, dto.E!.Count);
        }

        [Fact]
        public void ANullListIntoAnImmutableListMemberAgrees()
        {
            var source = new ConfSeq { E = null! };

            LanesAgree<ConfSeq, ConfSeqDto>(source, d => d.E is null);

            Assert.Null(((object)source).MapTo<ConfSeqDto>()!.E);
        }

        [Fact]
        public void EveryDeclaredPairWasActuallyGenerated()
        {
            // Without this the suite is decorative. A refused pair falls back to the runtime engine,
            // which is the same lane the comparison uses, so both sides agree and every test passes.
            // Making the generator's name matching case sensitive, which stops it matching anything
            // on one of these pairs, left all nineteen tests green until this was added.
            var registry = typeof(Mapper)
                .GetField("_generatedPairs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                !.GetValue(null)!;

            var keys = ((System.Collections.IEnumerable)registry.GetType().GetProperty("Keys")!.GetValue(registry)!)
                .Cast<object>()
                .Select(k => k.ToString() ?? "")
                .ToArray();

            var missing = typeof(LaneConformanceTests).Assembly
                .GetCustomAttributes(typeof(MapsicleGenerateAttribute), false)
                .Cast<MapsicleGenerateAttribute>()
                .Where(a => a.SourceType.Name.StartsWith("Conf", StringComparison.Ordinal)
                         || a.SourceType.Name.StartsWith("Lim", StringComparison.Ordinal))
                .Where(a => !keys.Any(k => k.Contains(a.SourceType.Name, StringComparison.Ordinal)
                                        && k.Contains(a.DestinationType.Name, StringComparison.Ordinal)))
                .Select(a => $"{a.SourceType.Name} into {a.DestinationType.Name}")
                .ToArray();

            Assert.True(missing.Length == 0,
                "these pairs were declared for generation and the generator refused them, so the "
                + "conformance comparison below is running the runtime lane against itself:\n  "
                + string.Join("\n  ", missing));
        }

        [Fact]
        public void TheTableCoversEveryPairTheAssemblyDeclares()
        {
            // A pair added to the declarations without a row here is the drift this file exists to
            // prevent: it would be generated, never compared, and the suite would stay green.
            var declared = typeof(LaneConformanceTests).Assembly
                .GetCustomAttributes(typeof(MapsicleGenerateAttribute), false)
                .Cast<MapsicleGenerateAttribute>()
                .Select(a => a.SourceType.Name)
                .Where(n => n.StartsWith("Conf", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

            var covered = new[]
            {
                nameof(ConfCaseEnum), nameof(ConfCasing), nameof(ConfControlled), nameof(ConfCovariant),
                nameof(ConfCrossEnum), nameof(ConfDerived), nameof(ConfEnumFit), nameof(ConfEnumText), nameof(ConfFlat), nameof(ConfFlatten),
                nameof(ConfKennel), nameof(ConfKinds), nameof(ConfLift), nameof(ConfList), nameof(ConfLoopOwner), nameof(ConfNest),
                nameof(ConfNullable), nameof(ConfOverridden), nameof(ConfOwner), nameof(ConfPartial), nameof(ConfRoot), nameof(ConfSeq), nameof(ConfShielded), nameof(ConfStamp),
                nameof(ConfTagged), nameof(ConfWiden),
            };

            Assert.Equal(covered, declared);
        }
    }
}
