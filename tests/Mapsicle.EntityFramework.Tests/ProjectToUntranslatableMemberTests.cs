using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle;
using Mapsicle.EntityFramework;
using Mapsicle.Fluent;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Mapsicle.EntityFramework.Tests
{
    public class PtuUser
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Password { get; set; }
        public string? Email { get; set; }
    }

    public class PtuOrder
    {
        public int Id { get; set; }
        public PtuUser? Customer { get; set; }
        public List<PtuUser> Watchers { get; set; } = new();
    }

    public class PtuUserView
    {
        public string Name { get; set; } = "";
        public string? Password { get; set; }
        public string? Email { get; set; }
    }

    public class PtuOrderView
    {
        public int Id { get; set; }
        public PtuUserView? Customer { get; set; }
        public List<PtuUserView> Watchers { get; set; } = new();
    }

    public class PtuContext : DbContext
    {
        public PtuContext(DbContextOptions<PtuContext> options) : base(options) { }
        public DbSet<PtuUser> Users => Set<PtuUser>();
        public DbSet<PtuOrder> Orders => Set<PtuOrder>();

        // Two relationships run between the same two types, so each names its own foreign key.
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<PtuOrder>().HasOne(o => o.Customer).WithMany().HasForeignKey("CustomerId");
            modelBuilder.Entity<PtuOrder>().HasMany(o => o.Watchers).WithOne().HasForeignKey("WatchedOrderId");
        }
    }

    /// <summary>
    /// A member configured with a delegate, which a query cannot carry, is not read from its column.
    /// </summary>
    /// <remarks>
    /// <c>ProjectTo</c> looked at <c>Ignore</c> and <c>MapFrom</c> only. A member with a
    /// <c>ResolveUsing</c> resolver or a <c>Condition</c> fell through to the by name binding, so
    /// the query selected the stored column: a password behind <c>ResolveUsing(_ => "***")</c> came
    /// back in full, and a member whose <c>Condition</c> was false came back filled, while
    /// <c>Map</c> on the same configuration returned the mask and nothing.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class ProjectToUntranslatableMemberTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly PtuContext _db;

        public ProjectToUntranslatableMemberTests()
        {
            Mapper.ClearCache();
            QueryableExtensions.ClearProjectionCache();
            _connection = new SqliteConnection("Data Source=:memory:");
            _connection.Open();
            _db = new PtuContext(new DbContextOptionsBuilder<PtuContext>().UseSqlite(_connection).Options);
            _db.Database.EnsureCreated();
            _db.Orders.Add(new PtuOrder
            {
                Customer = new PtuUser { Name = "ann", Password = "hunter2", Email = "ann@example.test" },
                Watchers = { new PtuUser { Name = "bob", Password = "swordfish", Email = "bob@example.test" } }
            });
            _db.SaveChanges();
            _db.ChangeTracker.Clear();
        }

        public void Dispose()
        {
            _db.Dispose();
            _connection.Dispose();
        }

        private static MapperConfiguration Masked() => new(cfg =>
        {
            cfg.CreateMap<PtuUser, PtuUserView>()
                .ForMember(d => d.Password, o => o.ResolveUsing(_ => "***"))
                .ForMember(d => d.Email, o => o.Condition(_ => false));
            cfg.CreateMap<PtuOrder, PtuOrderView>();
        });

        [Fact]
        public void AResolveUsingMemberIsNotProjectedFromTheRawColumn()
        {
            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(Masked()).Single();

            Assert.Null(row.Password);
        }

        [Fact]
        public void AMemberWithAConditionIsNotProjectedFromTheRawColumn()
        {
            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(Masked()).Single();

            Assert.Null(row.Email);
        }

        [Fact]
        public void TheUntypedOverloadLeavesThemOutToo()
        {
            IQueryable users = _db.Users.Where(u => u.Name == "ann");

            var row = users.ProjectTo<PtuUserView>(Masked()).Single();

            Assert.Null(row.Password);
            Assert.Null(row.Email);
        }

        [Fact]
        public void ANestedPairAndACollectionElementLeaveThemOutToo()
        {
            var order = _db.Orders.ProjectTo<PtuOrder, PtuOrderView>(Masked()).Single();

            Assert.Equal("ann", order.Customer!.Name);
            Assert.Null(order.Customer.Password);
            Assert.Null(order.Customer.Email);
            var watcher = Assert.Single(order.Watchers);
            Assert.Equal("bob", watcher.Name);
            Assert.Null(watcher.Password);
            Assert.Null(watcher.Email);
        }

        [Fact]
        public void AConditionOverAMapFromLeavesTheMemberOut()
        {
            // Map asks the condition before it reads the MapFrom source. A query cannot ask it,
            // so the member is not selected at all.
            var config = new MapperConfiguration(cfg => cfg.CreateMap<PtuUser, PtuUserView>()
                .ForMember(d => d.Email, o =>
                {
                    o.MapFrom(s => s.Name);
                    o.Condition(_ => false);
                }));

            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(config).Single();

            Assert.Null(row.Email);
            Assert.Null(config.CreateMapper().Map<PtuUserView>(new PtuUser { Name = "ann", Email = "x" })!.Email);
        }

        [Fact]
        public void AResolveUsingAfterAMapFromLeavesTheMemberOut()
        {
            // ResolveUsing replaced the resolver Map runs but kept the MapFrom expression, and
            // ProjectTo took that expression for the active rule and selected the password.
            var config = new MapperConfiguration(cfg =>
            {
                cfg.CreateMap<PtuUser, PtuUserView>()
                    .ForMember(d => d.Password, o =>
                    {
                        o.MapFrom(s => s.Password);
                        o.ResolveUsing(_ => "***");
                    })
                    .ForMember(d => d.Email, o => o.MapFrom(s => s.Email))
                    .ForMember(d => d.Email, o => o.ResolveUsing(_ => "hidden"));
                cfg.CreateMap<PtuOrder, PtuOrderView>();
            });

            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(config).Single();
            var order = _db.Orders.ProjectTo<PtuOrder, PtuOrderView>(config).Single();

            Assert.Null(row.Password);
            Assert.Null(row.Email);
            Assert.Null(order.Customer!.Password);
            Assert.Null(Assert.Single(order.Watchers).Password);
            Assert.Equal("***", config.CreateMapper().Map<PtuUserView>(new PtuUser { Password = "hunter2" })!.Password);
        }

        [Fact]
        public void Control_AMapFromAfterAResolveUsingIsProjected()
        {
            var config = new MapperConfiguration(cfg => cfg.CreateMap<PtuUser, PtuUserView>()
                .ForMember(d => d.Email, o =>
                {
                    o.ResolveUsing(_ => "hidden");
                    o.MapFrom(s => s.Name);
                }));

            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(config).Single();

            Assert.Equal("ann", row.Email);
            Assert.Equal("ann", config.CreateMapper().Map<PtuUserView>(new PtuUser { Name = "ann" })!.Email);
        }

        [Fact]
        public void Control_TheOtherMembersOfThePairAreStillProjected()
        {
            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(Masked()).Single();

            Assert.Equal("ann", row.Name);
        }

        [Fact]
        public void Control_AMapFromExpressionIsStillProjected()
        {
            var config = new MapperConfiguration(cfg => cfg.CreateMap<PtuUser, PtuUserView>()
                .ForMember(d => d.Email, o => o.MapFrom(s => s.Name)));

            var row = _db.Users.Where(u => u.Name == "ann").ProjectTo<PtuUser, PtuUserView>(config).Single();

            Assert.Equal("ann", row.Email);
            Assert.Equal("hunter2", row.Password);
        }

        [Fact]
        public void Control_MapOnTheSameConfigurationMasksAndWithholds()
        {
            var mapped = Masked().CreateMapper().Map<PtuUserView>(
                new PtuUser { Name = "ann", Password = "hunter2", Email = "ann@example.test" })!;

            Assert.Equal("***", mapped.Password);
            Assert.Null(mapped.Email);
        }

        [Fact]
        public void TheSkippedMemberIsNamedThroughTheLogger()
        {
            var lines = new List<string>();
            var previous = Mapper.Logger;
            Mapper.Logger = lines.Add;
            try
            {
                _db.Users.ProjectTo<PtuUser, PtuUserView>(Masked()).ToList();
            }
            finally
            {
                Mapper.Logger = previous;
            }

            Assert.Contains(lines, l => l.Contains("PtuUserView.Password") && l.Contains("ResolveUsing"));
            Assert.Contains(lines, l => l.Contains("PtuUserView.Email") && l.Contains("Condition"));
        }
    }
}
