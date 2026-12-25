using AutoMapper;
using AutoMapper.Internal;
using AutoMapper.QueryableExtensions;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>
/// What a project on an older AutoMapper sees change, as docs/compat-differences.md lists it under
/// "Coming from 9 to 13". Each answer is the one AutoMapper 14.0.0 gives.
/// </summary>
public class VersionChangeTests
{
    private static IMapper Mapper(Action<IMapperConfigurationExpression> configure) => new MapperConfiguration(configure).CreateMapper();

    [Fact]
    public void ANullSourceReturnsTheExistingDestinationUnchanged()
    {
        var existing = new HolderDto { Id = 7 };
        var result = Mapper(cfg => cfg.CreateMap<Holder, HolderDto>()).Map<Holder?, HolderDto>(null, existing);
        Assert.Same(existing, result);
        Assert.Equal(7, existing.Id);
    }

    [Fact]
    public void ANullListWithAMapOfItsOwnGivesAnEmptyList()
    {
        var mapper = Mapper(cfg =>
        {
            cfg.CreateMap<Inner, InnerDto>();
            cfg.CreateMap<List<Inner>, IEnumerable<InnerDto>>();
        });
        Assert.Empty(mapper.Map<List<Inner>?, IEnumerable<InnerDto>>(null));
    }

    [Fact]
    public void ANullNestedObjectClearsTheExistingOne()
    {
        var mapper = Mapper(cfg =>
        {
            cfg.CreateMap<Holder, HolderDto>();
            cfg.CreateMap<Inner, InnerDto>();
        });
        Assert.Null(mapper.Map(new Holder(), new HolderDto { Nested = new InnerDto() }).Nested);
        Assert.Equal(3, mapper.Map(new Holder { Nested = new Inner { X = 3 } }, new HolderDto { Nested = new InnerDto() }).Nested!.X);
    }

    [Fact]
    public void ProjectToUsesTheMapOfADerivedType()
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Row, Shape>().ReverseMap();
            cfg.CreateMap<Row, Circle>().IncludeBase<Row, Shape>().ForMember(d => d.Radius, o => o.MapFrom(s => s.Size)).ReverseMap();
        });
        var rows = new Shape[] { new Circle { Name = "c", Radius = 5 }, new Square { Name = "s" } }.AsQueryable().ProjectTo<Row>(configuration).ToList();
        Assert.Equal(new[] { ("c", 5), ("s", 0) }, rows.Select(row => (row.Name!, row.Size)));
    }

    [Fact]
    public void ANullOnTheWayToAMemberGivesNullOrZero()
    {
        var flattened = Mapper(cfg => cfg.CreateMap<Parcel, ParcelDto>());
        var configured = Mapper(cfg => cfg.CreateMap<Parcel, ParcelDto>()
            .ForMember(d => d.ToName, o => o.MapFrom(s => s.To!.Name))
            .ForMember(d => d.ToFloor, o => o.MapFrom(s => s.To!.Floor)));
        foreach (var mapper in new[] { flattened, configured })
        {
            foreach (var result in new[] { mapper.Map<ParcelDto>(new Parcel()), mapper.Map(new Parcel(), new ParcelDto()) })
            {
                Assert.Null(result.ToName);
                Assert.Equal(0, result.ToFloor);
            }
            Assert.Equal("a", mapper.Map<ParcelDto>(new Parcel { To = new Place { Name = "a" } }).ToName);
        }
    }

    [Fact]
    public void ProjectToFillsNoMemberOfAMapWithATypeConverter()
    {
        var source = new[] { new Inner { X = 3 } }.AsQueryable();
        Assert.Equal(0, source.ProjectTo<InnerDto>(new MapperConfiguration(cfg => cfg.CreateMap<Inner, InnerDto>().ConvertUsing(new InnerConverter()))).Single().X);
        Assert.Equal(300, source.ProjectTo<InnerDto>(new MapperConfiguration(cfg => cfg.CreateMap<Inner, InnerDto>().ConvertUsing(s => new InnerDto { X = s.X * 100 }))).Single().X);
    }

    [Fact]
    public void TheLastSettingOfAMemberCounts()
    {
        Assert.Equal("a", Name(o => o.MapFrom<NameResolver>(), o => o.MapFrom(s => s.Name)));
        Assert.Equal("resolved", Name(o => o.MapFrom(s => s.Name), o => o.MapFrom<NameResolver>()));

        static string? Name(Action<IMemberConfigurationExpression<Place, PlaceDto, string?>> first, Action<IMemberConfigurationExpression<Place, PlaceDto, string?>> last)
            => Mapper(cfg => cfg.CreateMap<Place, PlaceDto>().ForMember(d => d.Label, first).ForMember(d => d.Label, last))
                .Map<PlaceDto>(new Place { Name = "a" }).Label;
    }

    public class PlaceDto { public string? Label { get; set; } }
    public class NameResolver : IValueResolver<Place, object, string?>
    {
        public string? Resolve(Place source, object destination, string? member, ResolutionContext context) => "resolved";
    }

    [Fact]
    public void ADictionaryOfTheSameTypesHoldsTheValuesOfTheSource()
    {
        var mapper = Mapper(cfg => { cfg.CreateMap<Shelf, ShelfCopy>(); cfg.CreateMap<Inner, Inner>(); });
        var source = new Shelf { ByName = new() { ["a"] = [new Inner { X = 3 }] }, Rows = [[new Inner { X = 4 }]] };
        var result = mapper.Map<ShelfCopy>(source);
        Assert.NotSame(source.ByName, result.ByName);
        Assert.Same(source.ByName["a"], result.ByName["a"]);
        Assert.NotSame(source.Rows[0], result.Rows[0]);
        Assert.Equal(4, result.Rows[0][0].X);
    }

    [Fact]
    public void ANullInsideALambdaOfMapFromThrows()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Batch, BatchDto>().ForMember(d => d.Most, o => o.MapFrom(s => s.Rows!.Max(r => r!.X))));
        Assert.Equal(3, mapper.Map<BatchDto>(new Batch { Rows = [new Inner { X = 3 }] }).Most);
        Assert.Equal(0, mapper.Map<BatchDto>(new Batch()).Most);
        var error = Assert.Throws<AutoMapperMappingException>(() => mapper.Map<BatchDto>(new Batch { Rows = [null] }));
        Assert.IsType<NullReferenceException>(error.InnerException);
    }

    [Fact]
    public void AConstructorWithOneParameterOfTheSourceTypeBuildsTheMember()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateMap<Person, PersonDto>());
        configuration.AssertConfigurationIsValid();
        var mapper = configuration.CreateMapper();
        Assert.Equal("a@b", mapper.Map<PersonDto>(new Person { Email = "a@b" }).Email!.Value);
        Assert.Null(mapper.Map<PersonDto>(new Person()).Email);
    }

    [Fact]
    public void ValidationWithTwoKindsOfErrorThrowsThemTogether()
    {
        var both = new MapperConfiguration(cfg => { cfg.CreateMap<Person, HolderDto>(); cfg.CreateMap<Person, PersonWithLists>(); });
        var errors = Assert.Throws<AggregateException>(both.AssertConfigurationIsValid).InnerExceptions;
        Assert.Equal(2, errors.Count);
        Assert.All(errors, error => Assert.IsType<AutoMapperConfigurationException>(error));
        Assert.Throws<AutoMapperConfigurationException>(new MapperConfiguration(cfg => cfg.CreateMap<Person, HolderDto>()).AssertConfigurationIsValid);
    }

    [Fact]
    public void APathInMapFromHasNoSourceMember()
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Path, PathDto>()
                .ForMember(d => d.Total, o => o.MapFrom(s => s.Nested!.X))
                .ForMember(d => d.Other, o => o.MapFrom(s => s.Total));
        });
        var members = configuration.Internal().FindTypeMapFor<Path, PathDto>().PropertyMaps.ToDictionary(m => m.DestinationName, m => m.SourceMember?.Name);
        Assert.Null(members["Total"]);
        Assert.Equal("Total", members["Other"]);
        var mapped = configuration.CreateMapper().Map<PathDto>(new Path { Total = 1, Nested = new Inner { X = 2 } });
        Assert.Equal((2, 1), (mapped.Total, mapped.Other));
    }

    public class Path { public int Total { get; set; } public Inner? Nested { get; set; } }

    public class PathDto { public int Total { get; set; } public int Other { get; set; } }

    [Fact]
    public void AnArrayOnAnExistingObjectIsReplacedOnlyWhereItIsDeclaredAsOne()
    {
        var mapper = Mapper(cfg =>
        {
            cfg.CreateMap<Inner, InnerDto>();
            cfg.CreateMap<Crate, ArrayCrate>();
            cfg.CreateMap<Crate, ListCrate>();
            cfg.CreateMap<Crate, FixedCrate>();
        });
        var crate = new Crate { Items = [new Inner { X = 3 }] };
        InnerDto[] two = [new(), new()];

        Assert.Equal(3, Assert.Single(mapper.Map(crate, new ArrayCrate { Items = two }).Items!).X);
        Assert.Throws<AutoMapperMappingException>(() => mapper.Map(crate, new ListCrate { Items = two }));
        Assert.Equal(3, Assert.Single(mapper.Map(crate, new ListCrate { Items = [new(), new()] }).Items!).X);
        Assert.Equal(two, mapper.Map(crate, new FixedCrate(two)).Items);
        Assert.Equal([null, null], mapper.Map(new Crate(), new FixedCrate(two)).Items);
    }

    public class Crate { public List<Inner>? Items { get; set; } }
    public class ArrayCrate { public InnerDto[]? Items { get; set; } }
    public class ListCrate { public ICollection<InnerDto>? Items { get; set; } }
    public class FixedCrate(InnerDto[] items) { public InnerDto[] Items { get; } = items; }

    [Fact]
    public void ProjectToMapsEnumsAndListsAndConvertsConstructorArguments()
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Inner, InnerDto>();
            cfg.CreateMap<Job, JobSummary>();
            cfg.CreateMap<Job, JobCard>();
        });
        var jobs = new[] { new Job { State = JobState.Done, Steps = [new Inner { X = 3 }] } }.AsQueryable();

        var summary = jobs.ProjectTo<JobSummary>(configuration).Single();
        Assert.Equal((ShownState.Done, typeof(List<Inner>).ToString()), (summary.State, summary.Steps));
        var card = jobs.ProjectTo<JobCard>(configuration).Single();
        Assert.Equal(("Done", 3), (card.State, Assert.Single(card.Steps).X));
    }

    public enum JobState { Open, Done }
    public enum ShownState { Open, Done }
    public class Job { public JobState State { get; set; } public List<Inner>? Steps { get; set; } }
    public class JobSummary { public ShownState State { get; set; } public string? Steps { get; set; } }
    public class JobCard(string state, List<InnerDto> steps) { public string State { get; } = state; public List<InnerDto> Steps { get; } = steps; }

    [Fact]
    public void ANullClearsASimpleMemberThatUsesTheDestinationValue()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Pen, PenDto>().ForMember(d => d.Ink, o => o.UseDestinationValue()));

        Assert.Null(mapper.Map(new Pen(), new PenDto { Ink = "old" }).Ink);
        Assert.Equal("new", mapper.Map(new Pen { Ink = "new" }, new PenDto { Ink = "old" }).Ink);
    }

    [Fact]
    public void AFalseConditionLeavesAListAloneForANullSourceListToo()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Pen, PenDto>().ForMember(d => d.Refills, o => o.Condition(s => false)));

        Assert.Equal([1], mapper.Map(new Pen(), new PenDto { Refills = [1] }).Refills!);
        Assert.Empty(Mapper(cfg => cfg.CreateMap<Pen, PenDto>()).Map(new Pen(), new PenDto { Refills = [1] }).Refills!);
    }

    [Fact]
    public void ATransformAlsoChangesConstructorArguments() =>
        Assert.Equal("a!", Mapper(cfg => cfg.CreateMap<Pen, Quill>().AddTransform<string>(s => s + "!")).Map<Quill>(new Pen { Ink = "a" }).Ink);

    [Fact]
    public void AConstructorArgumentIsSetWithForCtorParamInMapAndProjectTo()
    {
        var byMember = Mapper(cfg => cfg.CreateMap<Pen, Quill>().ForMember(d => d.Ink, o => o.MapFrom(s => s.Brand)));
        var byParameter = Mapper(cfg => cfg.CreateMap<Pen, Quill>().ForCtorParam("ink", o => o.MapFrom(s => s.Brand)));
        var pen = new Pen { Ink = "ink", Brand = "brand" };

        Assert.Equal(("ink", "ink"), Both(byMember));
        Assert.Equal(("brand", "brand"), Both(byParameter));

        (string?, string?) Both(IMapper mapper) => (mapper.Map<Quill>(pen).Ink, mapper.ProjectTo<Quill>(new[] { pen }.AsQueryable()).Single().Ink);
    }

    [Fact]
    public void AnIgnoredFlattenedMemberIsNotWrittenBackByTheReversedMap()
    {
        Assert.Null(WrittenBack(cfg => cfg.CreateMap<Desk, DeskDto>().ForMember(d => d.LampColor, o => o.Ignore()).ReverseMap()).Lamp);
        Assert.Equal("red", WrittenBack(cfg => cfg.CreateMap<Desk, DeskDto>().ForMember(d => d.LampColor, o => o.Ignore()).ReverseMap()
            .ForPath(s => s.Lamp!.Color, o => o.MapFrom(d => d.LampColor))).Lamp!.Color);
    }

    [Fact]
    public void AGlobalIgnoreDoesNotProtectAChildFromTheReversedMapAndIgnoreDoes()
    {
        Assert.Equal("red", WrittenBack(cfg =>
        {
            cfg.AddGlobalIgnore("Lamp");
            cfg.CreateMap<Desk, DeskDto>().ReverseMap();
        }).Lamp!.Color);
        Assert.Null(WrittenBack(cfg => cfg.CreateMap<Desk, DeskDto>().ReverseMap().ForMember(s => s.Lamp, o => o.Ignore())).Lamp);
    }

    private static Desk WrittenBack(Action<IMapperConfigurationExpression> configure) => Mapper(configure).Map<Desk>(new DeskDto { LampColor = "red" });

    public class Desk { public Lamp? Lamp { get; set; } }
    public class Lamp { public string? Color { get; set; } }
    public class DeskDto { public string? LampColor { get; set; } }

    [Fact]
    public void ItemsOfACallWithoutOptionsAreReadWithTryGetItems()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Pen, PenDto>().ForMember(d => d.Ink, o => o.MapFrom((_, _, _, context) =>
            context.TryGetItems(out var items) && items.TryGetValue("ink", out var ink) ? ink : "none")));

        Assert.Equal("none", mapper.Map<PenDto>(new Pen()).Ink);
        Assert.Equal("red", mapper.Map<PenDto>(new Pen(), o => o.Items["ink"] = "red").Ink);
    }

    public class Pen { public string? Ink { get; set; } public string? Brand { get; set; } public List<int>? Refills { get; set; } }
    public class PenDto { public string? Ink { get; set; } public List<int>? Refills { get; set; } }
    public class Quill(string? ink) { public string? Ink { get; set; } = ink; }

    [Fact]
    public void ADefaultGivenToGetValueOrDefaultIsNotUsedForANull()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Switches, SwitchesDto>()
            .ForMember(d => d.First, o => o.MapFrom(s => s.First.GetValueOrDefault(true)))
            .ForMember(d => d.Second, o => o.MapFrom(s => s.Second ?? true)));

        var off = mapper.Map<SwitchesDto>(new Switches());
        Assert.Equal((false, true), (off.First, off.Second));
        Assert.True(mapper.Map<SwitchesDto>(new Switches { First = true }).First);
    }

    public class Switches { public bool? First { get; set; } public bool? Second { get; set; } }
    public class SwitchesDto { public bool First { get; set; } public bool Second { get; set; } }

    [Fact]
    public void AStringIsMappedToAnArrayOnlyWithAMapOfItsOwn()
    {
        var without = new MapperConfiguration(cfg => cfg.CreateMap<Rack, RackDto>());
        Assert.Throws<AutoMapperConfigurationException>(without.AssertConfigurationIsValid);
        Assert.Throws<AutoMapperMappingException>(() => without.CreateMapper().Map(new Rack { Tiles = "abc" }, new RackDto()));
        var with = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Rack, RackDto>();
            cfg.CreateMap<string, char[]>().ConvertUsing(s => s == null ? new char[0] : s.ToCharArray());
        });
        with.AssertConfigurationIsValid();
        Assert.Equal("abc", new string(with.CreateMapper().Map(new Rack { Tiles = "abc" }, new RackDto { Tiles = ['x'] }).Tiles));
        Assert.Empty(with.CreateMapper().Map(new Rack(), new RackDto { Tiles = ['x'] }).Tiles!);
    }

    public class Rack { public string? Tiles { get; set; } }
    public class RackDto { public char[]? Tiles { get; set; } }
    public class Person { public string? Email { get; set; } }
    public class PersonDto { public Address? Email { get; set; } }
    public class PersonWithLists { public List<int>? Email { get; set; } }
    public class Address(string value) { public string Value { get; } = value; }
    public class Batch { public List<Inner?>? Rows { get; set; } }
    public class BatchDto { public int Most { get; set; } = 9; }
    public class Shelf { public Dictionary<string, List<Inner>> ByName { get; set; } = []; public List<List<Inner>> Rows { get; set; } = []; }
    public class ShelfCopy { public Dictionary<string, List<Inner>> ByName { get; set; } = []; public List<List<Inner>> Rows { get; set; } = []; }
    public class Place { public string? Name { get; set; } public int Floor { get; set; } }
    public class Parcel { public Place? To { get; set; } }
    public class ParcelDto { public string? ToName { get; set; } = "unknown"; public int ToFloor { get; set; } = 9; }
    public class InnerConverter : ITypeConverter<Inner, InnerDto>
    {
        public InnerDto Convert(Inner source, InnerDto destination, ResolutionContext context) => new() { X = source.X * 100 };
    }

    public abstract class Shape { public string? Name { get; set; } }
    public class Circle : Shape { public int Radius { get; set; } }
    public class Square : Shape { }
    public class Row { public string? Name { get; set; } public int Size { get; set; } }
    /// <summary>
    /// The methods the drop-in adds for versions 9 and 10 left this variable without a type, CS8917, in C# before
    /// 13. The build for .NET 8 compiles this file as C# 12.
    /// </summary>
    [Fact]
    public void TheCheckCanBeHeldInAVariable()
    {
        var mapper = Mapper(cfg => cfg.CreateMap<Inner, InnerDto>());

        var check = mapper.ConfigurationProvider.AssertConfigurationIsValid;

        Assert.IsType<Action>(check);
        check();
    }

    public class Holder { public int Id { get; set; } public Inner? Nested { get; set; } }
    public class HolderDto { public int Id { get; set; } public InnerDto? Nested { get; set; } }
    public class Inner { public int X { get; set; } }
    public class InnerDto { public int X { get; set; } }
}
