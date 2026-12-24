using System.Linq.Expressions;
using AutoMapper;
using AutoMapper.Extensions.ExpressionMapping;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>
/// What the tests of AutoMapper.Extensions.ExpressionMapping do not cover. Those run in
/// Mapsicle.Compat.CompanionSuite. A filter can come from a request, so its size is not ours to choose.
/// </summary>
public class ExpressionMappingCompanionTests
{
    public class Order
    {
        public int Number { get; set; }
    }

    public class OrderDto
    {
        public int Id { get; set; }
    }

    private static readonly IMapper Mapper = new MapperConfiguration(cfg =>
    {
        cfg.AddExpressionMapping();
        cfg.CreateMap<Order, OrderDto>().ForMember(d => d.Id, o => o.MapFrom(s => s.Number)).ReverseMap();
    }).CreateMapper();

    private static Expression<Func<OrderDto, bool>> AnyOf(int conditions)
    {
        var dto = Expression.Parameter(typeof(OrderDto), "dto");
        var id = Expression.Property(dto, nameof(OrderDto.Id));
        Expression body = Expression.Equal(id, Expression.Constant(0));
        for (var number = 1; number < conditions; number++)
        {
            body = Expression.OrElse(body, Expression.Equal(id, Expression.Constant(number)));
        }
        return Expression.Lambda<Func<OrderDto, bool>>(body, dto);
    }

    public static readonly TheoryData<string> Ways = ["MapExpression", "Map", "UseAsDataSource"];

    private static int Matches(string way, int conditions)
    {
        var orders = new[] { new Order { Number = 1 }, new Order { Number = conditions + 1 } }.AsQueryable();
        var filter = AnyOf(conditions);
        return way switch
        {
            "MapExpression" => orders.Count(Mapper.MapExpression<Expression<Func<Order, bool>>>(filter)),
            "Map" => orders.Count(Mapper.Map<Expression<Func<Order, bool>>>(filter)),
            _ => orders.UseAsDataSource(Mapper).For<OrderDto>().Where(filter).ToList().Count,
        };
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void AFilterWithTooManyConditionsThrowsMappingTooDeep(string way) =>
        Assert.Throws<MappingTooDeepException>(() => OnStack.Run(OnStack.Small, () => Matches(way, 30_000)));

    [Theory]
    [MemberData(nameof(Ways))]
    public void AnOrdinaryFilterWorksOnASmallStack(string way) => Assert.Equal(1, OnStack.Run(OnStack.Small, () => Matches(way, 50)));
}
