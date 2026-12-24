using AutoMapper;

var mapper = new MapperConfiguration(cfg =>
{
    cfg.CreateMap<Product, ProductDto>();
    cfg.CreateMap<Product, Label>()
        .ForCtorParam("text", o => o.MapFrom(s => $"{s.Name} ({s.Price})"));
}).CreateMapper();

var tea = new Product("Tea", 4.5m, new Maker("Baryo", 2024));

Console.WriteLine(mapper.Map<ProductDto>(tea));
Console.WriteLine(mapper.Map<Label>(tea).Text);

record Maker(string Name, int Since);
record Product(string Name, decimal Price, Maker Maker);

// Filled through its constructor, MakerName by flattening.
record ProductDto(string Name, decimal Price, string MakerName);

class Label
{
    public Label(string text) => Text = text;
    public string Text { get; }
}
