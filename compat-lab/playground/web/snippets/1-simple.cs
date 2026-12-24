using AutoMapper;

var config = new MapperConfiguration(cfg => cfg.CreateMap<Order, OrderDto>());
config.AssertConfigurationIsValid();
var mapper = config.CreateMapper();

var dto = mapper.Map<OrderDto>(new Order { Id = 7, Customer = "Ada", Total = 129.50m, Lines = { "Tea", "Cups" } });

Console.WriteLine($"{dto.Id} {dto.Customer} {dto.Total} [{string.Join(", ", dto.Lines)}]");

class Order
{
    public int Id { get; set; }
    public string Customer { get; set; }
    public decimal Total { get; set; }
    public List<string> Lines { get; } = new();
}

class OrderDto
{
    public int Id { get; set; }
    public string Customer { get; set; }
    public decimal Total { get; set; }
    public string[] Lines { get; set; }
}
