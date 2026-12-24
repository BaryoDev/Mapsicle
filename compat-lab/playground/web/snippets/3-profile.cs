using AutoMapper;

var mapper = new MapperConfiguration(cfg => cfg.AddProfile<ShopProfile>()).CreateMapper();

var order = new Order
{
    Number = "A-100",
    Customer = new Customer { Name = "Grace", Address = new Address { City = "Manila", Country = "PH" } },
    Lines = { new Line { Product = "Tea", Quantity = 2, Price = 4.5m }, new Line { Product = "Cups", Quantity = 4, Price = 3m } },
};

var dto = mapper.Map<OrderDto>(order);

// CustomerName and CustomerAddressCity have no rule of their own. They are flattened by name.
Console.WriteLine($"{dto.Number} for {dto.CustomerName} in {dto.CustomerAddressCity}, total {dto.Total}");
foreach (var line in dto.Lines)
    Console.WriteLine($"  {line.Quantity} x {line.Product}");

class ShopProfile : Profile
{
    public ShopProfile()
    {
        CreateMap<Order, OrderDto>();
        CreateMap<Line, LineDto>();
    }
}

class Address { public string City { get; set; } public string Country { get; set; } }
class Customer { public string Name { get; set; } public Address Address { get; set; } }
class Line { public string Product { get; set; } public int Quantity { get; set; } public decimal Price { get; set; } }

class Order
{
    public string Number { get; set; }
    public Customer Customer { get; set; }
    public List<Line> Lines { get; } = new();
    public decimal GetTotal() => Lines.Sum(l => l.Quantity * l.Price);
}

class LineDto { public string Product { get; set; } public int Quantity { get; set; } }

class OrderDto
{
    public string Number { get; set; }
    public string CustomerName { get; set; }
    public string CustomerAddressCity { get; set; }
    public decimal Total { get; set; }
    public List<LineDto> Lines { get; set; }
}
