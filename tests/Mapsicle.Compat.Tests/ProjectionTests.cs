using AutoMapper;
using AutoMapper.Internal;
using AutoMapper.QueryableExtensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Mapsicle.Compat.Tests;

public class ProjectionTests
{
    public class Category
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public int? ParentId { get; set; }
        public Category? Parent { get; set; }
    }

    public class CategoryDto
    {
        public string? Name { get; set; }
        public CategoryDto? Parent { get; set; }
    }

    public class NamesDto
    {
        public string? Name { get; set; }
        public string? ParentName { get; set; }
    }

    private class Shop(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Category> Categories => Set<Category>();
    }

    private static Shop Open(SqliteConnection connection)
    {
        connection.Open();
        var shop = new Shop(new DbContextOptionsBuilder().UseSqlite(connection).Options);
        shop.Database.EnsureCreated();
        shop.Categories.Add(new() { Id = 1, Name = "Tools" });
        shop.Categories.Add(new() { Id = 2, Name = "Hammers", ParentId = 1 });
        shop.SaveChanges();
        return shop;
    }

    [Fact]
    public void ADatabaseReadsOnlyTheColumnsTheDestinationNeeds()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        using var shop = Open(connection);
        var configuration = new MapperConfiguration(cfg => cfg.CreateProjection<Category, NamesDto>());

        var query = shop.Categories.OrderBy(category => category.Id).ProjectTo<NamesDto>(configuration);

        Assert.DoesNotContain("SELECT \"c\".\"Id\"", query.ToQueryString());
        Assert.Equal([("Tools", null), ("Hammers", "Tools")], query.AsEnumerable().Select(dto => (dto.Name, dto.ParentName)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void ATypeThatContainsItselfIsProjectedAsDeepAsConfigured(int maxDepth, int parents)
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        using var shop = Open(connection);
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateProjection<Category, CategoryDto>();
            cfg.Internal().RecursiveQueriesMaxDepth = maxDepth;
        });

        var hammers = shop.Categories.Where(category => category.Id == 2).ProjectTo<CategoryDto>(configuration).Single();

        Assert.Equal("Hammers", hammers.Name);
        Assert.Equal(parents, hammers.Parent == null ? 0 : 1);
    }

    [Theory]
    [InlineData(OnStack.Small)]
    [InlineData(OnStack.Default)]
    public void AnImpossiblyDeepRecursionLimitIsRefusedInsteadOfEndingTheProcess(int stack)
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateProjection<Category, CategoryDto>();
            cfg.Internal().RecursiveQueriesMaxDepth = 30_000;
        });

        var error = Record.Exception(() => OnStack.Run(stack, () => new List<Category>().AsQueryable().ProjectTo<CategoryDto>(configuration).Expression));

        Assert.IsType<MappingTooDeepException>(error);
    }

    [Fact]
    public void AMissingParentIsNullInMemory()
    {
        var configuration = new MapperConfiguration(cfg => cfg.CreateProjection<Category, CategoryDto>().MaxDepth(3));

        var projected = new[] { new Category { Name = "Tools" } }.AsQueryable().ProjectTo<CategoryDto>(configuration).Single();

        Assert.Equal("Tools", projected.Name);
        Assert.Null(projected.Parent);
    }
}
