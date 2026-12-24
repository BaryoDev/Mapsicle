extern alias dropin;
extern alias genuine;
using System.Diagnostics;
using Mapsicle.Benchmarks;
using DropIn = dropin::AutoMapper;
using Genuine = genuine::AutoMapper;

// Maps the benchmark aggregate by hand, with AutoMapper 14.0.0 and with the drop-in, and prints time
// and bytes for each. The three take turns in short rounds and the fastest round of each counts, so
// other work on the machine disturbs them alike. Run it on an idle machine for a number to publish.

var order = AgHandwritten.Build();
var genuine14 = new Genuine.MapperConfiguration(cfg =>
{
    cfg.CreateMap<AgOrder, AgOrderDto>();
    cfg.CreateMap<AgCustomer, AgCustomerDto>();
    cfg.CreateMap<AgAddress, AgAddressDto>();
    cfg.CreateMap<AgCountry, AgCountryDto>();
    cfg.CreateMap<AgLine, AgLineDto>();
    cfg.CreateMap<AgDiscount, AgDiscountDto>();
}).CreateMapper();
var compat = new DropIn.MapperConfiguration(cfg =>
{
    cfg.CreateMap<AgOrder, AgOrderDto>();
    cfg.CreateMap<AgCustomer, AgCustomerDto>();
    cfg.CreateMap<AgAddress, AgAddressDto>();
    cfg.CreateMap<AgCountry, AgCountryDto>();
    cfg.CreateMap<AgLine, AgLineDto>();
    cfg.CreateMap<AgDiscount, AgDiscountDto>();
}).CreateMapper();
var flat = order.Lines[0].Discounts[0];
var many = Enumerable.Range(0, 100).Select(_ => flat).ToList();

Compare("aggregate", 2_000,
    () => AgHandwritten.Map(order), () => genuine14.Map<AgOrder, AgOrderDto>(order), () => compat.Map<AgOrder, AgOrderDto>(order));
Compare("one flat object", 20_000,
    () => new AgDiscountDto { Code = flat.Code, Percent = flat.Percent }, () => genuine14.Map<AgDiscount, AgDiscountDto>(flat), () => compat.Map<AgDiscount, AgDiscountDto>(flat));
Compare("list of 100 flat objects", 500,
    () =>
    {
        var result = new List<AgDiscountDto>(many.Count);
        for (var i = 0; i < many.Count; i++)
        {
            result.Add(new() { Code = many[i].Code, Percent = many[i].Percent });
        }
        return result;
    },
    () => genuine14.Map<List<AgDiscountDto>>(many), () => compat.Map<List<AgDiscountDto>>(many));

static void Compare(string name, int calls, params Func<object>[] ways)
{
    if (ways.Select(way => System.Text.Json.JsonSerializer.Serialize(way())).Distinct().Count() != 1)
    {
        throw new InvalidOperationException($"{name}: the results differ, so the times would not compare the same work.");
    }
    var best = Enumerable.Repeat(double.MaxValue, ways.Length).ToArray();
    var bytes = new long[ways.Length];
    for (var round = 0; round < 1_000; round++)
    {
        for (var way = 0; way < ways.Length; way++)
        {
            var map = ways[way];
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var call = 0; call < calls; call++)
            {
                map();
            }
            var elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds / calls;
            bytes[way] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / calls;
            best[way] = Math.Min(best[way], elapsed);
        }
    }
    string[] labels = ["by hand", "AutoMapper 14.0.0", "Mapsicle.Compat"];
    Console.WriteLine(name);
    for (var way = 0; way < ways.Length; way++)
    {
        Console.WriteLine($"  {labels[way],-18} {best[way],9:F1} ns  {best[way] / best[0],5:F2}x by hand  {best[way] / best[1],5:F2}x AutoMapper  {bytes[way],6} bytes");
    }
}
