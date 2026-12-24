using System.ComponentModel;
using System.Globalization;
using AutoMapper;
using AutoMapper.Configuration;
using AutoMapper.Configuration.Conventions;
using AutoMapper.Internal;
using AutoMapper.Internal.Mappers;
using AutoMapper.Mappers;
using AutoMapper.QueryableExtensions;
using AutoMapper.QueryableExtensions.Impl;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using IConfigurationProvider = AutoMapper.IConfigurationProvider;

namespace Mapsicle.Compat.Tests;

/// <summary>
/// Code written for AutoMapper 9 to 13 that version 14 no longer compiles. The usings above are part
/// of the test: a file being moved still has them.
/// </summary>
public class EarlierVersionTests
{
    public class Source
    {
        public int Id { get; set; } = 1;
        public string? Name { get; set; } = "name";
        public string? Secret { get; set; } = "secret";
    }

    public class Destination
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Secret { get; set; }
    }

    public class IgnoringDestination
    {
        public int Id { get; set; }

        [AutoMapper.IgnoreMap]
        public string? Secret { get; set; } = "untouched";

        [AutoMapper.IgnoreMap]
        public string? NotInTheSource { get; set; }
    }

    public class AliasedSource
    {
        [MapTo("Title")]
        public string? Name { get; set; }
    }

    public class TitledDestination
    {
        public string? Title { get; set; }
    }

    [Fact]
    public void ForAllOtherMembersLeavesTheConfiguredOnes()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateMap<Source, Destination>()
            .ForMember(d => d.Name, o => o.MapFrom(s => s.Name + "!"))
            .ForAllOtherMembers(o => o.Ignore()));

        var mapped = configuration.CreateMapper().Map<Destination>(new Source());

        Assert.Equal((0, "name!", null), (mapped.Id, mapped.Name, mapped.Secret));
        configuration.AssertConfigurationIsValid();
    }

    /// <summary>
    /// Members are compared by name, as versions 9 and 10 did. A lambda names the member where it was
    /// first declared, so one configured on a class that overrides it was ignored as well, and its
    /// value was lost without an error.
    /// </summary>
    [Fact]
    public void ForAllOtherMembersLeavesOnesDeclaredElsewhere()
    {
        var overridden = Bare<Overriding>(map => map.ForMember(d => d.Name, o => o.MapFrom(s => s.Name)));
        var hidden = Bare<Hiding>(map => map.ForMember(d => ((Named)d).Name, o => o.MapFrom(s => s.Name)));
        var fromInterface = Bare<Implementing>(ByInterface);
        var path = Bare<Holding>(map => map.ForPath(d => d.Inner!.Name, o => o.MapFrom(s => s.Name)));

        Assert.Equal(("name", 0), (overridden.Name, overridden.Id));
        Assert.Equal(("name", 0), (hidden.Name, hidden.Id));
        Assert.Equal(("name", 0), (fromInterface.Name, fromInterface.Id));
        Assert.Equal(("name", "name", 0), (path.Inner!.Name, path.Name, path.Id));

        static T Bare<T>(Action<IMappingExpression<Source, T>> configure) => new MapperConfiguration(cfg =>
        {
            var map = cfg.CreateMap<Source, T>();
            configure(map);
            map.ForAllOtherMembers(o => o.Ignore());
        }).CreateMapper().Map<T>(new Source { Id = 4 });

        static void ByInterface<T>(IMappingExpression<Source, T> map) where T : INamed => map.ForMember(d => d.Name, o => o.MapFrom(s => s.Name));
    }

    public interface INamed { string? Name { get; set; } }
    public class Named { public virtual string? Name { get; set; } }
    public class Overriding : Named { public int Id { get; set; } public override string? Name { get; set; } }
    public class Hiding : Named { public int Id { get; set; } public new string? Name { get; set; } }
    public class Implementing : INamed { public int Id { get; set; } public string? Name { get; set; } }
    public class Holding { public int Id { get; set; } public string? Name { get; set; } public Named? Inner { get; set; } }

    [Fact]
    public void ForAllMapsAndForAllPropertyMapsNeedNoInternal()
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Source, Destination>();
            cfg.ForAllMaps((_, map) => map.ForMember("Name", o => o.Ignore()));
            cfg.ForAllPropertyMaps(map => map.SourceMember?.Name == "Secret", (_, o) => o.Ignore());
        });

        var mapped = configuration.CreateMapper().Map<Destination>(new Source());

        Assert.Equal((1, null, null), (mapped.Id, mapped.Name, mapped.Secret));
    }

    [Fact]
    public void ForAllMapsWorksInsideAProfile()
    {
        var configuration = new MapperConfiguration(cfg => cfg.AddProfile<IgnoringProfile>());

        Assert.Null(configuration.CreateMapper().Map<Destination>(new Source()).Name);
    }

    private class IgnoringProfile : Profile
    {
        public IgnoringProfile()
        {
            CreateMap<Source, Destination>();
            ForAllMaps((_, map) => map.ForMember("Name", o => o.Ignore()));
        }
    }

    [Fact]
    public void IgnoreMapIgnoresAndPassesValidation()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateMap<Source, IgnoringDestination>());

        var mapped = configuration.CreateMapper().Map<IgnoringDestination>(new Source());

        Assert.Equal((1, "untouched"), (mapped.Id, mapped.Secret));
        configuration.AssertConfigurationIsValid();
    }

    [Fact]
    public void MapToNamesTheDestination()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<AliasedSource, TitledDestination>()).CreateMapper();

        Assert.Equal("a title", mapper.Map<TitledDestination>(new AliasedSource { Name = "a title" }).Title);
    }

    [Fact]
    public void AdditiveTypeMapCreationAllowsTwoOfTheSame()
    {
        void Configure(IMapperConfigurationExpression cfg, bool allow)
        {
            cfg.Advanced.AllowAdditiveTypeMapCreation = allow;
            cfg.AddProfile<FirstProfile>();
            cfg.AddProfile<SecondProfile>();
        }

        new MapperConfiguration(cfg => Configure(cfg, true)).AssertConfigurationIsValid();
        Assert.Throws<DuplicateTypeMapConfigurationException>(() => new MapperConfiguration(cfg => Configure(cfg, false)).AssertConfigurationIsValid());
    }

    private class FirstProfile : Profile
    {
        public FirstProfile() => CreateMap<Source, Destination>();
    }

    private class SecondProfile : Profile
    {
        public SecondProfile() => CreateMap<Source, Destination>();
    }

    [Fact]
    public void ContextOptionsGiveServicesWithAndWithoutCallOptions()
    {
        var mapper = new MapperConfiguration(cfg =>
        {
            cfg.ConstructServicesUsing(type => type == typeof(Suffix) ? new Suffix("?") : null!);
            cfg.CreateMap<Source, Destination>().ForMember(d => d.Name, o => o.MapFrom((s, _, _, context) =>
                s.Name + context.Options.CreateInstance<Suffix>().Text + ((Suffix)context.Options.ServiceCtor(typeof(Suffix))).Text));
        }).CreateMapper();

        Assert.Equal("name??", mapper.Map<Destination>(new Source()).Name);
        Assert.Equal("name??", mapper.Map<Destination>(new Source(), o => o.Items["unused"] = 1).Name);
#if !NETSTANDARD_ASSET
        Assert.IsType<Suffix>(mapper.ServiceCtor(typeof(Suffix)));
#endif
    }

    private record Suffix(string Text);

    [Fact]
    public void ContextOptionsCarryItemsAndRefuseToLoseThem()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Source, Destination>()
            .ForMember(d => d.Name, o => o.MapFrom((_, _, _, context) => context.Options.Items["key"]))).CreateMapper();

        Assert.Equal("item", mapper.Map<Destination>(new Source(), o => o.Items["key"] = "item").Name);
        Assert.IsType<InvalidOperationException>(Assert.Throws<AutoMapperMappingException>(() => mapper.Map<Destination>(new Source())).InnerException);
    }

    [Fact]
    public void TypeMapsAreFoundWithoutInternal()
    {
        IConfigurationProvider configuration = new MapperConfiguration(cfg => cfg.CreateMap<Source, Destination>());

        Assert.Single(configuration.GetAllTypeMaps());
        Assert.Equal(typeof(Destination), configuration.FindTypeMapFor<Source, Destination>().DestinationType);
        Assert.Equal(typeof(Destination), configuration.FindTypeMapFor(typeof(Source), typeof(Destination)).DestinationType);
        Assert.Equal(typeof(Destination), configuration.ResolveTypeMap(typeof(Source), typeof(Destination)).DestinationType);
        Assert.Null(configuration.FindTypeMapFor<Destination, Source>());
    }

    [Fact]
    public void MappersCanBeAddedWithoutInternal()
    {
        var mapper = new MapperConfiguration(cfg => cfg.Mappers.Insert(0, new Shouting())).CreateMapper();

        Assert.Equal("QUIET", mapper.Map<string>("quiet"));
    }

    private class Shouting : ObjectMapper<string, string>
    {
        public override bool IsMatch(TypePair context) => context.SourceType == typeof(string) && context.DestinationType == typeof(string);
        public override string Map(string source, string destination, Type sourceType, Type destinationType, ResolutionContext context) => source.ToUpperInvariant();
    }

    [TypeConverter(typeof(MoneyConverter))]
    public record Money(decimal Amount);

    private class MoneyConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) => new Money(decimal.Parse((string)value, CultureInfo.InvariantCulture));
    }

    public class Billed { public Money? Total { get; set; } }

    public class Bill { public string? Total { get; set; } }

    [Fact]
    public void ADeclaredTypeConverterIsUsedWhenNothingElseFits()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateMap<Bill, Billed>());

        Assert.Equal(new Money(12.5m), configuration.CreateMapper().Map<Billed>(new Bill { Total = "12.5" }).Total);
        configuration.AssertConfigurationIsValid();
    }

    public class Texts { public string? Value { get; set; } }

    public class Parsed<T> { public T? Value { get; set; } }

    private static T? Parse<T>(string? text) =>
        new MapperConfiguration(cfg => cfg.CreateMap<Texts, Parsed<T>>()).CreateMapper().Map<Parsed<T>>(new Texts { Value = text }).Value;

    /// <summary>The converters of .NET make 0001-01-01, midnight or an empty color of blank text, and nothing said so.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void BlankTextIsNotMadeIntoADateNobodyWrote(string blank)
    {
        foreach (var parse in new Action[] { () => Parse<DateOnly>(blank), () => Parse<DateOnly?>(blank), () => Parse<TimeOnly>(blank), () => Parse<System.Drawing.Color>(blank), () => Parse<DateTime>(blank) })
        {
            Assert.IsType<FormatException>(Assert.Throws<AutoMapperMappingException>(parse).GetBaseException());
        }
    }

    [Fact]
    public void TextThatHoldsAValueIsStillConverted()
    {
        Assert.Equal(new DateOnly(2021, 3, 4), Parse<DateOnly>("2021-03-04"));
        Assert.Equal(new TimeOnly(10, 20), Parse<TimeOnly?>("10:20"));
        Assert.Equal(System.Drawing.Color.Red, Parse<System.Drawing.Color>("Red"));
        Assert.Null(Parse<DateOnly?>(null));
    }

    [TypeConverter(typeof(TallyConverter))]
    public readonly record struct Tally(int Count);

    private class TallyConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => sourceType == typeof(string);
        public override object ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) => new Tally(((string)value).Length);
    }

    [Fact]
    public void AConverterOfYourOwnDecidesAboutBlankText() => Assert.Equal(new Tally(0), Parse<Tally>(""));

    public class NoConverter { public Destination? Total { get; set; } }

    [Fact]
    public void WithoutAConverterTheMapIsStillMissing()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateMap<Bill, NoConverter>());

        Assert.Throws<AutoMapperConfigurationException>(configuration.AssertConfigurationIsValid);
        Assert.Throws<AutoMapperMappingException>(() => configuration.CreateMapper().Map<NoConverter>(new Bill { Total = "x" }));
    }

    [Fact]
    public void TheMapperIsRegisteredByEveryShapeOfAddAutoMapper()
    {
        Action<IServiceCollection>[] ways =
        [
            services => services.AddAutoMapper(typeof(FirstProfile)),
            services => services.AddAutoMapper(typeof(FirstProfile).Assembly),
            services => services.AddAutoMapper(cfg => cfg.CreateMap<Source, Destination>()),
            services => services.AddAutoMapper(cfg => cfg.CreateMap<Source, Destination>(), Type.EmptyTypes),
            services => services.AddAutoMapper((_, cfg) => cfg.CreateMap<Source, Destination>(), Array.Empty<Type>(), ServiceLifetime.Singleton),
        ];
        foreach (var way in ways)
        {
            var services = new ServiceCollection();
            way(services);

            using var provider = services.BuildServiceProvider(validateScopes: true);

            Assert.Equal(1, provider.GetRequiredService<IMapper>().Map<Destination>(new Source()).Id);
        }
    }
}
