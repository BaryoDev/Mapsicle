using AutoMapper;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>A compiled map allocates what it returns and nothing else.</summary>
public class AllocationTests
{
    public enum Channel { Web, Mobile }

    public enum ChannelDto { Mobile, Web }

    public class Address
    {
        public string City { get; set; } = "Cebu";
    }

    public class AddressDto
    {
        public string? City { get; set; }
    }

    public class Order
    {
        public int Id { get; set; } = 1;
        public Channel Channel { get; set; } = Channel.Mobile;
        public DateTime? Shipped { get; set; } = DateTime.UnixEpoch;
        public Address Address { get; set; } = new();
        public List<Address> Stops { get; set; } = [new(), new()];
    }

    public class OrderDto
    {
        public long Id { get; set; }
        public ChannelDto Channel { get; set; }
        public DateTime? Shipped { get; set; }
        public AddressDto? Address { get; set; }
        public List<AddressDto>? Stops { get; set; }
        public string? AddressCity { get; set; }
    }

    [Fact]
    public void AMapAllocatesOnlyItsResult()
    {
        var mapper = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Order, OrderDto>();
            cfg.CreateMap<Address, AddressDto>();
        }).CreateMapper();
        var order = new Order();

        var byHand = BytesPerCall(() => ByHand(order));

        Assert.True(byHand > 0, "nothing was measured");
        Assert.Equal(byHand, BytesPerCall(() => mapper.Map<Order, OrderDto>(order)));
        Assert.Equal(byHand, BytesPerCall(() => mapper.Map<OrderDto>(order)));
    }

    [Fact]
    public void MappingOntoAnExistingObjectAllocatesNothing()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Address, AddressDto>()).CreateMapper();
        var (source, destination) = (new Address(), new AddressDto());

        Assert.Equal(0, BytesPerCall(() => mapper.Map(source, destination)));
    }

    // The list grows as items are added, as the list the mapper fills does.
    private static OrderDto ByHand(Order order)
    {
        var stops = new List<AddressDto>();
        foreach (var stop in order.Stops)
        {
            stops.Add(new() { City = stop.City });
        }
        return new()
        {
            Id = order.Id,
            Channel = order.Channel == Channel.Mobile ? ChannelDto.Mobile : ChannelDto.Web,
            Shipped = order.Shipped,
            Address = new() { City = order.Address.City },
            Stops = stops,
            AddressCity = order.Address.City,
        };
    }

    private static long BytesPerCall(Func<object> map)
    {
        const int Calls = 1_000;
        for (var call = 0; call < Calls; call++)
        {
            map();
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var call = 0; call < Calls; call++)
        {
            map();
        }
        return (GC.GetAllocatedBytesForCurrentThread() - before) / Calls;
    }
}
