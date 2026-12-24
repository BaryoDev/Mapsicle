using System;
using System.Collections.Generic;
using AutoMapper;

namespace App
{
    public interface IGreeter { string Greet(string name); }

    public class OrderProfile : Profile
    {
        public OrderProfile()
        {
            CreateMap<Order, OrderDto>()
                .ForMember(d => d.Stamp, o => o.MapFrom(s => Guid.NewGuid()))
                .ForMember(d => d.Greeting, o => o.MapFrom<GreetingResolver>());
            CreateMap<Line, LineDto>().ReverseMap();
            CreateMap<Buyer, BuyerDto>();
            CreateMap(typeof(Box<>), typeof(BoxDto<>));
            CreateMap<Point, PointDto>();
        }
    }

    public class GreetingResolver : IValueResolver<Order, OrderDto, string>
    {
        private readonly IGreeter _greeter;
        public GreetingResolver(IGreeter greeter) => _greeter = greeter;
        public string Resolve(Order source, OrderDto destination, string member, ResolutionContext context) => _greeter.Greet(source.Kind);
    }

    public class NeedsGreeter : Profile
    {
        public NeedsGreeter(IGreeter greeter)
        {
            var greeting = greeter.Greet("someone");
            CreateMap<Chain, Chain>().ForMember(d => d.Id, o => o.MapFrom(s => greeting.Length));
        }
    }

    public class Refuses : Profile
    {
        public Refuses(string name) => throw new InvalidOperationException("no profile today");
    }

    public static class InCode
    {
        // Ends the process, which the probe has to survive and report.
        static int Forever(int depth) => depth < 0 ? 0 : 1 + Forever(depth + 1) + Forever(depth + 2);

        public static MapperConfiguration Create(bool nulls) => new MapperConfiguration(c =>
        {
            c.AllowNullCollections = nulls;
            c.CreateMap<Fatal, Marked>().ForMember(d => d.Id, o => o.MapFrom(s => Forever(s.Id)));
            c.CreateMap<Marked, Fatal>();
        });
    }

    [AutoMap(typeof(Buyer))]
    public class BuyerCard { public string Name { get; set; } }
}
