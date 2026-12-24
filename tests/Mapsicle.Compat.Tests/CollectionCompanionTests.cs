using AutoMapper;
using AutoMapper.EquivalencyExpression;
using AutoMapper.Internal;
using AutoMapper.Internal.Mappers;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>What the tests of AutoMapper.Collection do not cover. Those run in Mapsicle.Compat.CompanionSuite.</summary>
public class CollectionCompanionTests
{
    public class Line
    {
        public int Id { get; set; }
        public string? Text { get; set; }
        public List<Line> Children { get; set; } = [];
    }

    public class LineDto
    {
        public int Id { get; set; }
        public string? Text { get; set; }
        public List<LineDto> Children { get; set; } = [];
    }

    private sealed class PrefixMapper : ObjectMapper<List<int>, List<string>>
    {
        public override List<string> Map(List<int> source, List<string> destination, Type sourceType, Type destinationType, ResolutionContext context) =>
            source.ConvertAll(item => "custom " + item);
    }

    private static IMapper Equivalent() => new MapperConfiguration(cfg =>
    {
        cfg.AddCollectionMappers();
        cfg.CreateMap<Line, LineDto>().EqualityComparison((line, dto) => line.Id == dto.Id);
    }).CreateMapper();

    private static List<Line> Lines(int depth)
    {
        List<Line> lines = [];
        for (var id = depth; id > 0; id--)
        {
            lines = [new() { Id = id, Text = "new", Children = lines }];
        }
        return lines;
    }

    private static List<LineDto> LineDtos(int depth)
    {
        List<LineDto> lines = [];
        for (var id = depth; id > 0; id--)
        {
            lines = [new() { Id = id, Text = "old", Children = lines }];
        }
        return lines;
    }

    [Fact]
    public void AMatchedItemIsUpdatedInPlace()
    {
        var existing = new LineDto { Id = 1, Text = "old" };
        List<LineDto> destination = [existing, new() { Id = 3 }];

        Equivalent().Map(new List<Line> { new() { Id = 1, Text = "new" }, new() { Id = 2, Text = "added" } }, destination);

        Assert.Equal([1, 2], destination.Select(line => line.Id));
        Assert.Same(existing, destination[0]);
        Assert.Equal("new", existing.Text);
    }

    [Fact]
    public void ADeepGraphOfMatchedItemsThrowsInsteadOfEndingTheProcess() =>
        Assert.Throws<MappingTooDeepException>(() => OnStack.Run(OnStack.Small, () => Equivalent().Map(Lines(30_000), LineDtos(30_000)).Count));

    [Theory]
    [InlineData(OnStack.Small, 30)]
    [InlineData(OnStack.Big, 30_000)]
    public void AGraphOfMatchedItemsThatFitsIsMappedToTheLastLevel(int stack, int depth)
    {
        var destination = LineDtos(depth);

        OnStack.Run(stack, () => Equivalent().Map(Lines(depth), destination).Count);

        var levels = 0;
        for (var line = destination.SingleOrDefault(); line != null; line = line.Children.SingleOrDefault(), levels++)
        {
            Assert.Equal("new", line.Text);
        }
        Assert.Equal(depth, levels);
    }

    [Fact]
    public void AMapperAddedToOneConfigurationIsNotUsedByAnother()
    {
        var customised = new MapperConfiguration(cfg =>
        {
            cfg.AddCollectionMappers();
            var mappers = cfg.Internal().Mappers;
            mappers.Insert(mappers.FindIndex(mapper => mapper is CollectionMapper), new PrefixMapper());
        }).CreateMapper();
        var plain = new MapperConfiguration(cfg => cfg.AddCollectionMappers()).CreateMapper();

        Assert.Equal(["custom 1"], customised.Map(new List<int> { 1 }, new List<string>()));
        Assert.Equal(["1"], plain.Map(new List<int> { 1 }, new List<string>()));
    }
}
