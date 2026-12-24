using AutoMapper;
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

    public abstract class Shape { public string? Name { get; set; } }
    public class Circle : Shape { public int Radius { get; set; } }
    public class Square : Shape { }
    public class Row { public string? Name { get; set; } public int Size { get; set; } }
    public class Holder { public int Id { get; set; } public Inner? Nested { get; set; } }
    public class HolderDto { public int Id { get; set; } public InnerDto? Nested { get; set; } }
    public class Inner { public int X { get; set; } }
    public class InnerDto { public int X { get; set; } }
}
