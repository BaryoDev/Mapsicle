using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autofac;
using AutoMapper;
using AutoMapper.EquivalencyExpression;
using Microsoft.EntityFrameworkCore;
using Xunit;

// Outside Mapsicle.*, where IMapper and the like would mean the core's own types first.
namespace DocsSamples.ReplacedByHand
{
    /// <summary>
    /// The samples under "Two packages to replace by hand" in docs/migrating-from-automapper.md, compiled
    /// and executed. If you change a sample in the guide, change it here in the same commit.
    /// </summary>
    public class PackagesReplacedByHandTests
    {
        [Fact]
        public void AutofacRegistersTheProfilesAndWhatTheyName()
        {
            var assembly = typeof(OrderProfile).Assembly;
            var builder = new ContainerBuilder();
            builder.RegisterType<Clock>().AsSelf();

            builder.RegisterAssemblyTypes(assembly).AssignableTo<Profile>().As<Profile>().SingleInstance();

            foreach (var type in new[]
            {
                typeof(ITypeConverter<,>), typeof(IValueResolver<,,>), typeof(IMemberValueResolver<,,,>),
                typeof(IValueConverter<,>), typeof(IMappingAction<,>)
            })
            {
                builder.RegisterAssemblyTypes(assembly).AsClosedTypesOf(type).AsSelf();
            }

            builder.Register(c => new MapperConfiguration(cfg => cfg.AddProfiles(c.Resolve<IEnumerable<Profile>>())))
                .AsSelf().As<IConfigurationProvider>().SingleInstance();

            builder.Register(c => c.Resolve<MapperConfiguration>().CreateMapper(c.Resolve<IComponentContext>().Resolve))
                .As<IMapper>().InstancePerLifetimeScope();

            using var container = builder.Build();
            using var scope = container.BeginLifetimeScope();
            var mapper = scope.Resolve<IMapper>();

            Assert.Equal("3 at noon", mapper.Map<Label>(new Order { Id = 3 }).Text);
            Assert.Equal("at noon", mapper.Map<Stamp>(new Order { Id = 3 }).Text);
            Assert.Equal("done at noon", mapper.Map<Receipt>(new Order { Id = 3 }).Text);
            Assert.Same(container.Resolve<MapperConfiguration>(), scope.Resolve<IConfigurationProvider>());
        }

        [Fact]
        public async Task EntityFrameworkUpdatesTheRowWithTheKeyAndAddsTheOthers()
        {
            var mapper = new MapperConfiguration(cfg =>
            {
                cfg.AddCollectionMappers();
                cfg.CreateMap<OrderDto, Order>().EqualityComparison((dto, order) => dto.Id == order.Id);
            }).CreateMapper();
            await using var db = new Shop(new DbContextOptionsBuilder<Shop>().UseInMemoryDatabase(nameof(PackagesReplacedByHandTests)).Options);
            var kept = new Order { Id = 1, Reference = "old" };
            db.Orders.Add(kept);
            await db.SaveChangesAsync();

            foreach (var dto in new[] { new OrderDto { Id = 1, Reference = "new" }, new OrderDto { Id = 2, Reference = "added" } })
            {
                var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == dto.Id);
                if (order is null)
                    db.Orders.Add(mapper.Map<Order>(dto));
                else
                    mapper.Map(dto, order);
            }
            await db.SaveChangesAsync();

            Assert.Equal("new", kept.Reference);
            Assert.Equal(new[] { "new", "added" }, db.Orders.OrderBy(o => o.Id).Select(o => o.Reference));

            var list = new List<Order> { kept };
            mapper.Map(new List<OrderDto> { new() { Id = 1, Reference = "newer" } }, list);
            Assert.Same(kept, Assert.Single(list));
            Assert.Equal("newer", kept.Reference);
        }

        public class Shop(DbContextOptions<Shop> options) : DbContext(options)
        {
            public DbSet<Order> Orders => Set<Order>();
        }

        public class Order
        {
            public int Id { get; set; }
            public string? Reference { get; set; }
        }

        public class OrderDto
        {
            public int Id { get; set; }
            public string? Reference { get; set; }
        }

        public class Label { public string? Text { get; set; } }
        public class Stamp { public string? Text { get; set; } }
        public class Receipt { public string? Text { get; set; } }
        public class Clock { public string Now => "noon"; }

        public class OrderProfile : Profile
        {
            public OrderProfile(Clock clock)
            {
                Assert.NotNull(clock);
                CreateMap<Order, Label>().ForMember(d => d.Text, o => o.MapFrom<LabelText>());
                CreateMap<Order, Stamp>().ConvertUsing<OrderStamp>();
                CreateMap<Order, Receipt>().ForMember(d => d.Text, o => o.Ignore()).AfterMap<FillReceipt>();
            }
        }

        public class LabelText(Clock clock) : IValueResolver<Order, Label, string?>
        {
            public string? Resolve(Order source, Label destination, string? member, ResolutionContext context) => $"{source.Id} at {clock.Now}";
        }

        public class OrderStamp(Clock clock) : ITypeConverter<Order, Stamp>
        {
            public Stamp Convert(Order source, Stamp destination, ResolutionContext context) => new() { Text = $"at {clock.Now}" };
        }

        public class FillReceipt(Clock clock) : IMappingAction<Order, Receipt>
        {
            public void Process(Order source, Receipt destination, ResolutionContext context) => destination.Text = $"done at {clock.Now}";
        }
    }
}
