using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle.Fluent;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// A configured pair maps through its configuration wherever it sits in the graph.
    /// </summary>
    /// <remarks>
    /// It did not. Only the pair handed to <c>Map</c>, and the elements of a collection handed to
    /// <c>Map</c>, went through the configuration. A member of that pair was filled by the core
    /// convention mapper, which has never heard of the configuration, so
    /// <c>ForMember(d => d.Password, o => o.Ignore())</c> on the user pair kept the password out
    /// of <c>Map&lt;UserView&gt;(user)</c> and copied it into <c>Map&lt;OrderView&gt;(order).Customer</c>.
    ///
    /// Each configuration feature is asserted once per container shape, so a shape that still
    /// leaks cannot hide behind one that does not.
    /// </remarks>
    public class FluentNestedConfigurationTests
    {
        public class FncUser
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public string? Email { get; set; }
            public int Age { get; set; }
        }

        public class FncAdmin : FncUser
        {
            public int Level { get; set; }
        }

        public class FncUserView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public string? Email { get; set; }
            public string? Display { get; set; }
            public string? Stamp { get; set; }
        }

        public class FncAdminView : FncUserView
        {
            public int Level { get; set; }
        }

        public class FncShipment
        {
            public string Carrier { get; set; } = "";
            public FncUser? Receiver { get; set; }
        }

        public class FncShipmentView
        {
            public string Carrier { get; set; } = "";
            public FncUserView? Receiver { get; set; }
        }

        public class FncEnvelope
        {
            public string Label { get; set; } = "";
            public FncUser? Owner { get; set; }
            public List<FncUser> Copies { get; set; } = new();
        }

        public class FncEnvelopeView
        {
            public string Label { get; set; } = "";
            public FncUserView? Owner { get; set; }
            public List<FncUserView> Copies { get; set; } = new();
        }

        public class FncReceipt
        {
            public string Number { get; set; } = "";
            public FncUser? Buyer { get; set; }
        }

        public record FncReceiptView(string Number, FncUserView? Buyer);

        public class FncOrderBase
        {
            public int Id { get; set; }
        }

        public interface IFncOrder
        {
            int Id { get; }
        }

        public class FncOrder : FncOrderBase, IFncOrder
        {
            public FncUser? Customer { get; set; }
            public List<FncUser> Watchers { get; set; } = new();
            public FncUser[] Reviewers { get; set; } = Array.Empty<FncUser>();
            public IEnumerable<FncUser> Followers { get; set; } = new List<FncUser>();
            public Dictionary<string, FncUser> ByRole { get; set; } = new();
            public List<FncUser> Readers { get; set; } = new();
            public List<FncUser> Voters { get; set; } = new();
            public List<FncUser> Subscribers { get; set; } = new();
            public FncShipment? Shipment { get; set; }
            public FncEnvelope? Envelope { get; set; }
            public FncReceipt? Receipt { get; set; }
        }

        public class FncOrderView
        {
            public int Id { get; set; }
            public FncUserView? Customer { get; set; }
            public List<FncUserView> Watchers { get; set; } = new();
            public FncUserView[] Reviewers { get; set; } = Array.Empty<FncUserView>();
            public IEnumerable<FncUserView> Followers { get; set; } = new List<FncUserView>();
            public Dictionary<string, FncUserView> ByRole { get; set; } = new();
            public IReadOnlyList<FncUserView> Readers { get; set; } = new List<FncUserView>();
            public HashSet<FncUserView> Voters { get; set; } = new();
            public List<FncUserView> Subscribers { get; } = new();
            public FncShipmentView? Shipment { get; set; }
            public FncEnvelopeView? Envelope { get; set; }
            public FncReceiptView? Receipt { get; set; }
        }

        private static FncUser Ann() => new() { Name = "ann", Password = "hunter2", Email = "ann@example.test", Age = 10 };

        private static FncOrder OrderHolding(Func<FncUser> user) => new()
        {
            Id = 7,
            Customer = user(),
            Watchers = { user() },
            Reviewers = new[] { user() },
            Followers = new List<FncUser> { user() },
            ByRole = { ["owner"] = user() },
            Readers = { user() },
            Voters = { user() },
            Subscribers = { user() },
            Shipment = new FncShipment { Carrier = "post", Receiver = user() },
            Envelope = new FncEnvelope { Label = "gift", Owner = user(), Copies = { user() } },
            Receipt = new FncReceipt { Number = "R-1", Buyer = user() },
        };

        /// <summary>How many users <see cref="OrderHolding"/> puts in one order.</summary>
        private const int UsersPerOrder = 12;

        /// <summary>
        /// Every place a user sits in an order, by the name the theories report it under.
        /// </summary>
        private static readonly Dictionary<string, Func<FncOrderView, FncUserView>> Shapes = new()
        {
            ["member"] = v => v.Customer!,
            ["List"] = v => v.Watchers.Single(),
            ["array"] = v => v.Reviewers.Single(),
            ["IEnumerable"] = v => v.Followers.Single(),
            ["dictionary value"] = v => v.ByRole["owner"],
            ["IReadOnlyList"] = v => v.Readers.Single(),
            ["HashSet"] = v => v.Voters.Single(),
            ["getter-only collection"] = v => v.Subscribers.Single(),
            ["two levels down"] = v => v.Shipment!.Receiver!,
            ["member of an unconfigured pair"] = v => v.Envelope!.Owner!,
            ["list of an unconfigured pair"] = v => v.Envelope!.Copies.Single(),
            ["member of an unconfigured record"] = v => v.Receipt!.Buyer!,
        };

        public static IEnumerable<object[]> ShapeNames() => Shapes.Keys.Select(name => new object[] { name });

        /// <summary>
        /// The order pair and the shipment pair are configured. The envelope and receipt pairs are
        /// deliberately not, so two of the shapes reach the user pair through a pair the
        /// configuration says nothing about.
        /// </summary>
        private static IMapper MapperWith(Action<IMapperConfigurationExpression> userPair) =>
            new MapperConfiguration(c =>
            {
                userPair(c);
                c.CreateMap<FncOrder, FncOrderView>();
                c.CreateMap<FncShipment, FncShipmentView>();
            }).CreateMapper();

        private static FncUserView NestedView(IMapper mapper, string shape, Func<FncUser>? user = null) =>
            Shapes[shape](mapper.Map<FncOrderView>(OrderHolding(user ?? Ann))!);

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AnIgnoreOnAPairHoldsWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore()));

            var view = NestedView(mapper, shape);

            Assert.Null(view.Password);
            Assert.Equal("ann", view.Name);
            Assert.Equal("ann@example.test", view.Email);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AMapFromOnAPairAppliesWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Display, o => o.MapFrom(s => s.Name + "!")));

            Assert.Equal("ann!", NestedView(mapper, shape).Display);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AResolveUsingOnAPairAppliesWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.ResolveUsing(s => "***")));

            Assert.Equal("***", NestedView(mapper, shape).Password);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AFailedConditionOnAPairLeavesTheMemberUnmappedWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Email, o => o.Condition(s => s.Age >= 18)));

            var view = NestedView(mapper, shape);

            Assert.Null(view.Email);
            Assert.Equal("ann", view.Name);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void APassedConditionOnAPairStillMapsTheMemberWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Email, o => o.Condition(s => s.Age >= 18)));

            var view = NestedView(mapper, shape, () => new FncUser { Name = "bea", Email = "bea@example.test", Age = 30 });

            Assert.Equal("bea@example.test", view.Email);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void ABeforeMapOnAPairRunsWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().BeforeMap((s, d) => d.Stamp = "before:" + s.Name));

            Assert.Equal("before:ann", NestedView(mapper, shape).Stamp);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AnAfterMapOnAPairRunsWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().AfterMap((s, d) => d.Password = "after:" + s.Name));

            Assert.Equal("after:ann", NestedView(mapper, shape).Password);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AConstructUsingOnAPairBuildsTheNestedDestination(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ConstructUsing(s => new FncUserView { Name = "built:" + s.Name }));

            var view = NestedView(mapper, shape);

            Assert.Equal("built:ann", view.Name);
            Assert.Null(view.Password);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AConverterForAPairConvertsTheNestedValue(string shape)
        {
            var mapper = MapperWith(c => c.CreateConverter<FncUser, FncUserView>(s => new FncUserView { Name = "converted:" + s.Name }));

            var view = NestedView(mapper, shape);

            Assert.Equal("converted:ann", view.Name);
            Assert.Null(view.Password);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void AReverseMapAppliesItsConfigurationWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUserView, FncUser>().ReverseMap().ForMember(d => d.Password, o => o.Ignore()));

            var view = NestedView(mapper, shape);

            Assert.Null(view.Password);
            Assert.Equal("ann", view.Name);
        }

        public class FncUserProfile : MapsicleProfile
        {
            protected override void Configure() =>
                CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void APairConfiguredInAProfileAppliesWhenThePairIsNested(string shape)
        {
            var mapper = MapperWith(c => c.AddProfile<FncUserProfile>());

            var view = NestedView(mapper, shape);

            Assert.Null(view.Password);
            Assert.Equal("ann", view.Name);
        }

        /// <summary>
        /// A member declared as the base type and holding a derived instance maps as the instance
        /// it holds, which is what <c>Map&lt;TDest&gt;(object)</c> and a top level list already do.
        /// </summary>
        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void ANestedDerivedInstanceUsesTheMapForItsRuntimeType(string shape)
        {
            var mapper = MapperWith(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Display, o => o.ResolveUsing(s => "user"));
                c.CreateMap<FncAdmin, FncUserView>()
                    .ForMember(d => d.Display, o => o.ResolveUsing(s => "admin"))
                    .ForMember(d => d.Password, o => o.Ignore());
            });
            Func<FncUser> admin = () => new FncAdmin { Name = "root", Password = "hunter2", Level = 9 };

            var topLevel = mapper.Map<FncUserView>(admin())!;
            var nested = NestedView(mapper, shape, admin);

            Assert.Equal("admin", topLevel.Display);
            Assert.Equal("admin", nested.Display);
            Assert.Null(nested.Password);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void ANestedDerivedInstanceWithNoMapOfItsOwnUsesTheBaseMap(string shape)
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore()));
            Func<FncUser> admin = () => new FncAdmin { Name = "root", Password = "hunter2", Level = 9 };

            Assert.Null(mapper.Map<FncUserView>(admin())!.Password);

            var nested = NestedView(mapper, shape, admin);

            Assert.Null(nested.Password);
            Assert.Equal("root", nested.Name);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void ANestedInstanceOfAnIncludedPairComesBackAsTheDerivedDestination(string shape)
        {
            var mapper = MapperWith(c =>
            {
                c.CreateMap<FncUser, FncUserView>().Include<FncAdmin, FncAdminView>();
                c.CreateMap<FncAdmin, FncAdminView>().ForMember(d => d.Password, o => o.Ignore());
            });

            var nested = NestedView(mapper, shape, () => new FncAdmin { Name = "root", Password = "hunter2", Level = 9 });

            var admin = Assert.IsType<FncAdminView>(nested);
            Assert.Equal(9, admin.Level);
            Assert.Null(admin.Password);
        }

        [Fact]
        public void EachNestedInstanceIsMappedThroughItsPairExactlyOnce()
        {
            var calls = 0;
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().AfterMap((s, d) => calls++));

            mapper.Map<FncOrderView>(OrderHolding(Ann));

            Assert.Equal(UsersPerOrder, calls);
        }

        [Fact]
        public void ANullNestedMemberStaysNullAndRunsNoHook()
        {
            var calls = 0;
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().BeforeMap((s, d) => calls++));

            var view = mapper.Map<FncOrderView>(new FncOrder { Id = 3, Customer = null, Shipment = new FncShipment { Receiver = null } })!;

            Assert.Equal(3, view.Id);
            Assert.Null(view.Customer);
            Assert.Null(view.Shipment!.Receiver);
            Assert.Empty(view.Watchers);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void ANullElementInANestedListStaysNullBetweenConfiguredOnes()
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore()));
            var order = new FncOrder { Watchers = { Ann(), null!, Ann() }, Subscribers = { Ann(), null!, Ann() } };

            var view = mapper.Map<FncOrderView>(order)!;

            Assert.Equal(3, view.Watchers.Count);
            Assert.Null(view.Watchers[0].Password);
            Assert.Null(view.Watchers[1]);
            Assert.Equal("ann", view.Watchers[2].Name);
            Assert.Equal(3, view.Subscribers.Count);
            Assert.Null(view.Subscribers[1]);
            Assert.Null(view.Subscribers[2].Password);
        }

        [Fact]
        public void AMemberTheParentIgnoresIsNotMappedThroughItsPair()
        {
            var calls = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().BeforeMap((s, d) => calls++);
                c.CreateMap<FncShipment, FncShipmentView>().ForMember(d => d.Receiver, o => o.Ignore());
            }).CreateMapper();

            var view = mapper.Map<FncShipmentView>(new FncShipment { Carrier = "post", Receiver = Ann() })!;

            Assert.Equal("post", view.Carrier);
            Assert.Null(view.Receiver);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void AMemberTheParentResolvesItselfKeepsTheParentsValue()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Display, o => o.ResolveUsing(s => "from the user pair"));
                c.CreateMap<FncShipment, FncShipmentView>()
                    .ForMember(d => d.Receiver, o => o.ResolveUsing(s => new FncUserView { Name = "from the shipment pair" }));
            }).CreateMapper();

            var view = mapper.Map<FncShipmentView>(new FncShipment { Receiver = Ann() })!;

            Assert.Equal("from the shipment pair", view.Receiver!.Name);
            Assert.Null(view.Receiver.Display);
        }

        public class FncPlain { public int Count { get; set; } public FncPlainInner? Inner { get; set; } }
        public class FncPlainInner { public string Note { get; set; } = ""; }
        public class FncPlainView { public long Count { get; set; } public FncPlainInnerView? Inner { get; set; } }
        public class FncPlainInnerView { public string Note { get; set; } = ""; }
        public class FncHolder { public FncPlain? Plain { get; set; } public List<FncPlain> Plains { get; set; } = new(); }
        public class FncHolderView { public FncPlainView? Plain { get; set; } public List<FncPlainView> Plains { get; set; } = new(); }

        [Fact]
        public void ANestedPairWithNoMapStillMapsByConvention()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncHolder, FncHolderView>();
            }).CreateMapper();
            var plain = new FncPlain { Count = 5, Inner = new FncPlainInner { Note = "kept" } };

            var view = mapper.Map<FncHolderView>(new FncHolder { Plain = plain, Plains = { plain } })!;

            Assert.Equal(5L, view.Plain!.Count);
            Assert.Equal("kept", view.Plain.Inner!.Note);
            Assert.Equal(5L, view.Plains.Single().Count);
            Assert.Equal("kept", view.Plains.Single().Inner!.Note);
        }

        public class FncEmployee
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public FncEmployee? Manager { get; set; }
        }

        public class FncEmployeeView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public FncEmployeeView? Manager { get; set; }
        }

        [Fact]
        public void APairThatIsBothTheTopLevelAndANestedMemberAppliesAtBothLevels()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncEmployee, FncEmployeeView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            var employee = new FncEmployee
            {
                Name = "dev",
                Password = "p1",
                Manager = new FncEmployee { Name = "lead", Password = "p2", Manager = new FncEmployee { Name = "cto", Password = "p3" } },
            };

            var view = mapper.Map<FncEmployeeView>(employee)!;

            Assert.Equal("dev", view.Name);
            Assert.Null(view.Password);
            Assert.Equal("lead", view.Manager!.Name);
            Assert.Null(view.Manager.Password);
            Assert.Equal("cto", view.Manager.Manager!.Name);
            Assert.Null(view.Manager.Manager.Password);
            Assert.Null(view.Manager.Manager.Manager);
        }

        public class FncBuyer
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public List<FncPurchase> Purchases { get; set; } = new();
        }

        public class FncPurchase
        {
            public int Id { get; set; }
            public FncBuyer? Buyer { get; set; }
        }

        public class FncBuyerView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public List<FncPurchaseView> Purchases { get; set; } = new();
        }

        public class FncPurchaseView
        {
            public int Id { get; set; }
            public FncBuyerView? Buyer { get; set; }
        }

        /// <summary>
        /// A cycle with a configured pair on it stops, as it did when the core mapped it, and the
        /// configuration holds on every level that was mapped before it stopped.
        /// </summary>
        [Fact]
        public void ACycleThroughAConfiguredPairStopsAndKeepsTheConfigurationAtEveryLevel()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncBuyer, FncBuyerView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncPurchase, FncPurchaseView>();
            }).CreateMapper();
            var buyer = new FncBuyer { Name = "ann", Password = "hunter2" };
            var purchase = new FncPurchase { Id = 1, Buyer = buyer };
            buyer.Purchases.Add(purchase);

            var view = mapper.Map<FncPurchaseView>(purchase)!;

            var levels = 0;
            for (var at = view; at?.Buyer != null; at = at.Buyer.Purchases.FirstOrDefault())
            {
                Assert.Equal("ann", at.Buyer.Name);
                Assert.Null(at.Buyer.Password);
                levels++;
            }

            // The purchase is on the way down when the buyer's list reaches it again, and that is
            // where the map stops.
            Assert.Equal(1, levels);
            Assert.Null(Assert.Single(view.Buyer!.Purchases));
        }

        [Fact]
        public void ACycleThroughACollectionOfAConfiguredPairDoesNotMultiply()
        {
            // Every purchase used to expand the whole buyer again down to the ceiling: two
            // purchases built 131,071 buyers, and three did not return.
            var built = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncBuyer, FncBuyerView>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => built++);
                c.CreateMap<FncPurchase, FncPurchaseView>();
            }).CreateMapper();
            var buyer = new FncBuyer { Name = "ann", Password = "hunter2" };
            buyer.Purchases.Add(new FncPurchase { Id = 1, Buyer = buyer });
            buyer.Purchases.Add(new FncPurchase { Id = 2, Buyer = buyer });

            var view = mapper.Map<FncBuyerView>(buyer)!;
            var ontoExisting = mapper.Map(buyer, new FncBuyerView());

            Assert.Equal(2, built);
            Assert.Null(view.Password);
            Assert.Equal(new[] { 1, 2 }, view.Purchases.Select(p => p.Id));
            Assert.All(view.Purchases, p => Assert.Null(p.Buyer));
            Assert.Equal(new[] { 1, 2 }, ontoExisting.Purchases.Select(p => p.Id));
            Assert.All(ontoExisting.Purchases, p => Assert.Null(p.Buyer));
        }

        public class FncLink
        {
            public int Value { get; set; }
            public string? Secret { get; set; }
            public FncLink? Next { get; set; }
        }

        public class FncLinkView
        {
            public int Value { get; set; }
            public string? Secret { get; set; }
            public FncLinkView? Next { get; set; }
        }

        /// <summary>
        /// The depth ceiling decides when to start looking for a cycle, not where mapping ends, so
        /// a chain with no cycle in it maps whole through a configured pair as it does by convention.
        /// </summary>
        [Fact]
        public void AChainOfAConfiguredPairDeeperThanTheCeilingMapsWhole()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncLink, FncLinkView>().ForMember(d => d.Secret, o => o.Ignore())).CreateMapper();
            FncLink? head = null;
            for (var i = 199; i >= 0; i--) head = new FncLink { Value = i, Secret = "s" + i, Next = head };

            var length = 0;
            for (var at = mapper.Map<FncLinkView>(head); at != null; at = at.Next)
            {
                Assert.Equal(length, at.Value);
                Assert.Null(at.Secret);
                length++;
            }

            Assert.Equal(200, length);
        }

        [Fact]
        public void ConfiguringTheNestedPairAfterTheParentHasMappedTakesEffect()
        {
            ITypeMapExpression<FncUser, FncUserView> userPair = null!;
            var mapper = new MapperConfiguration(c =>
            {
                userPair = c.CreateMap<FncUser, FncUserView>();
                c.CreateMap<FncOrder, FncOrderView>();
            }).CreateMapper();

            var before = mapper.Map<FncOrderView>(OrderHolding(Ann))!;
            Assert.All(Shapes.Values, pick => Assert.Equal("hunter2", pick(before).Password));

            userPair.ForMember(d => d.Password, o => o.Ignore());

            var after = mapper.Map<FncOrderView>(OrderHolding(Ann))!;
            Assert.All(Shapes.Values, pick => Assert.Null(pick(after).Password));
        }

        /// <summary>
        /// Which members reach a configured pair is settled once per mapper, which is only sound
        /// because the set of pairs cannot grow after the configuration is built.
        /// </summary>
        [Fact]
        public void APairCannotBeAddedOnceTheConfigurationIsBuilt()
        {
            IMapperConfigurationExpression expression = null!;
            _ = new MapperConfiguration(c => expression = c);

            Assert.Throws<InvalidOperationException>(() => expression.CreateMap<FncUser, FncUserView>());
            Assert.Throws<InvalidOperationException>(() => expression.CreateConverter<FncUser, FncUserView>(s => new FncUserView()));
        }

        [Fact]
        public void TwoMappersFromOneConfigurationBothApplyNestedConfiguration()
        {
            var config = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncOrder, FncOrderView>();
            });

            var first = config.CreateMapper().Map<FncOrderView>(OrderHolding(Ann))!;
            var second = config.CreateMapper().Map<FncOrderView>(OrderHolding(Ann))!;

            Assert.All(Shapes.Values, pick => Assert.Null(pick(first).Password));
            Assert.All(Shapes.Values, pick => Assert.Null(pick(second).Password));
        }

        [Fact]
        public void ManyThreadsMappingTheSameNewPairAllApplyNestedConfiguration()
        {
            var mapper = MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore()));

            var views = Enumerable.Range(0, 64).AsParallel().WithDegreeOfParallelism(8)
                .Select(_ => mapper.Map<FncOrderView>(OrderHolding(Ann))!).ToList();

            Assert.Equal(64, views.Count);
            Assert.All(views, view => Assert.All(Shapes.Values, pick =>
            {
                Assert.Null(pick(view).Password);
                Assert.Equal("ann", pick(view).Name);
            }));
        }

        // Entry points. Each one has to apply nested configuration the way Map<TDest>(object) does.

        private static IMapper IgnoringPassword() =>
            MapperWith(c => c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore()));

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void TheTypedEntryPointAppliesNestedConfiguration(string shape)
        {
            var view = IgnoringPassword().Map<FncOrder, FncOrderView>(OrderHolding(Ann))!;

            Assert.Null(Shapes[shape](view).Password);
            Assert.Equal("ann", Shapes[shape](view).Name);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void MappingOntoAnExistingDestinationAppliesNestedConfiguration(string shape)
        {
            var existing = new FncOrderView { Id = -1 };

            var view = IgnoringPassword().Map(OrderHolding(Ann), existing);

            Assert.Same(existing, view);
            Assert.Equal(7, view.Id);
            Assert.Null(Shapes[shape](view).Password);
            Assert.Equal("ann", Shapes[shape](view).Name);
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void ATopLevelListAppliesNestedConfigurationInEveryElement(string shape)
        {
            var views = IgnoringPassword().Map<List<FncOrderView>>(new List<FncOrder> { OrderHolding(Ann), OrderHolding(Ann) })!;

            Assert.Equal(2, views.Count);
            Assert.All(views, view => Assert.Null(Shapes[shape](view).Password));
            Assert.All(views, view => Assert.Equal("ann", Shapes[shape](view).Name));
        }

        [Theory]
        [MemberData(nameof(ShapeNames))]
        public void TheMapperFromTheContainerAppliesNestedConfiguration(string shape)
        {
            using var provider = new ServiceCollection()
                .AddMapsicle(c =>
                {
                    c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                    c.CreateMap<FncOrder, FncOrderView>();
                })
                .BuildServiceProvider();

            var view = provider.GetRequiredService<IMapper>().Map<FncOrderView>(OrderHolding(Ann))!;

            Assert.Null(Shapes[shape](view).Password);
            Assert.Equal("ann", Shapes[shape](view).Name);
        }

        [Fact]
        public void AnUnconfiguredTopLevelPairAppliesNestedConfiguration()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            var envelope = new FncEnvelope { Label = "gift", Owner = Ann(), Copies = { Ann() } };

            var typed = mapper.Map<FncEnvelope, FncEnvelopeView>(envelope)!;
            var untyped = mapper.Map<FncEnvelopeView>(envelope)!;
            var inPlace = mapper.Map(envelope, new FncEnvelopeView());
            var listed = mapper.Map<List<FncEnvelopeView>>(new[] { envelope })!.Single();

            Assert.All(new[] { typed, untyped, inPlace, listed }, view =>
            {
                Assert.Equal("gift", view.Label);
                Assert.Equal("ann", view.Owner!.Name);
                Assert.Null(view.Owner.Password);
                Assert.Null(view.Copies.Single().Password);
            });
        }

        [Fact]
        public void AnUnconfiguredTopLevelRecordAppliesNestedConfiguration()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();

            var view = mapper.Map<FncReceiptView>(new FncReceipt { Number = "R-9", Buyer = Ann() })!;

            Assert.Equal("R-9", view.Number);
            Assert.Equal("ann", view.Buyer!.Name);
            Assert.Null(view.Buyer.Password);
        }

        [Fact]
        public void InPlaceAConditionOnTheParentMemberStillMapsItThroughTheNestedPair()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncShipment, FncShipmentView>().ForMember(d => d.Receiver, o => o.Condition(s => s.Carrier == "post"));
            }).CreateMapper();
            var kept = new FncUserView { Name = "kept" };

            var mapped = mapper.Map(new FncShipment { Carrier = "post", Receiver = Ann() }, new FncShipmentView { Receiver = kept });
            var skipped = mapper.Map(new FncShipment { Carrier = "air", Receiver = Ann() }, new FncShipmentView { Receiver = kept });

            Assert.Equal("ann", mapped.Receiver!.Name);
            Assert.Null(mapped.Receiver.Password);
            Assert.Same(kept, skipped.Receiver);
        }

        // A member whose source type is already the destination type is handed over by reference.
        // That stays so unless the configuration has a map for the pair, in which case the map runs.

        public class FncTag { public string Text { get; set; } = ""; }

        public class FncBox
        {
            public FncUser? Owner { get; set; }
            public List<FncUser> Members { get; set; } = new();
            public Dictionary<string, FncUser> Named { get; set; } = new();
            public List<FncUser> Guests { get; set; } = new();
            public FncTag? Tag { get; set; }
            public List<FncTag> Tags { get; set; } = new();
        }

        public class FncBoxCopy
        {
            public FncUser? Owner { get; set; }
            public List<FncUser> Members { get; set; } = new();
            public Dictionary<string, FncUser> Named { get; set; } = new();
            public List<FncUser> Guests { get; } = new();
            public FncTag? Tag { get; set; }
            public List<FncTag> Tags { get; set; } = new();
        }

        private static FncBox Box() => new()
        {
            Owner = Ann(),
            Members = { Ann() },
            Named = { ["a"] = Ann() },
            Guests = { Ann() },
            Tag = new FncTag { Text = "t" },
            Tags = { new FncTag { Text = "t" } },
        };

        private static readonly Dictionary<string, Func<FncBoxCopy, FncUser>> SameTypeShapes = new()
        {
            ["member"] = b => b.Owner!,
            ["List"] = b => b.Members.Single(),
            ["dictionary value"] = b => b.Named["a"],
            ["getter-only collection"] = b => b.Guests.Single(),
        };

        public static IEnumerable<object[]> SameTypeShapeNames() => SameTypeShapes.Keys.Select(name => new object[] { name });

        [Theory]
        [MemberData(nameof(SameTypeShapeNames))]
        public void AMapFromATypeToItselfAppliesToANestedMemberOfThatType(string shape)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUser>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var box = Box();

            var constructed = SameTypeShapes[shape](mapper.Map<FncBoxCopy>(box)!);
            var inPlace = SameTypeShapes[shape](mapper.Map(box, new FncBoxCopy()));

            Assert.All(new[] { constructed, inPlace }, user =>
            {
                Assert.Equal("ann", user.Name);
                Assert.Null(user.Password);
            });
            Assert.Equal("hunter2", box.Owner!.Password);
        }

        [Fact]
        public void AMemberOfTheDestinationTypeWithNoMapIsStillSharedWithTheSource()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var box = Box();

            var copy = mapper.Map<FncBoxCopy>(box)!;

            Assert.Same(box.Owner, copy.Owner);
            Assert.Same(box.Members, copy.Members);
            Assert.Same(box.Named, copy.Named);
            Assert.Same(box.Guests.Single(), copy.Guests.Single());
            Assert.Same(box.Tag, copy.Tag);
            Assert.Same(box.Tags, copy.Tags);
        }

        [Fact]
        public void AMapFromATypeToItselfLeavesMembersOfOtherTypesShared()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUser>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var box = Box();

            var copy = mapper.Map<FncBoxCopy>(box)!;

            Assert.NotSame(box.Owner, copy.Owner);
            Assert.Same(box.Tag, copy.Tag);
            Assert.Same(box.Tags, copy.Tags);
        }

        // The typed entry point names a source type, and the caller's variable can be declared
        // above what it holds. Planning for the declared type found no pair for an order passed
        // as its base class, its interface or object, so the whole graph went to the core mapper.

        private static readonly Dictionary<string, Func<IMapper, FncOrder, FncOrderView?>> DeclaredAs = new()
        {
            ["base class"] = (mapper, order) => mapper.Map<FncOrderBase, FncOrderView>(order),
            ["interface"] = (mapper, order) => mapper.Map<IFncOrder, FncOrderView>(order),
            ["object"] = (mapper, order) => mapper.Map<object, FncOrderView>(order),
        };

        private static readonly Dictionary<string, Func<IMapper, FncOrder, FncOrderView, FncOrderView>> DeclaredOnto = new()
        {
            ["base class"] = (mapper, order, view) => mapper.Map<FncOrderBase, FncOrderView>(order, view),
            ["interface"] = (mapper, order, view) => mapper.Map<IFncOrder, FncOrderView>(order, view),
            ["object"] = (mapper, order, view) => mapper.Map<object, FncOrderView>(order, view),
        };

        public static IEnumerable<object[]> DeclaredShapeNames() =>
            from declared in DeclaredAs.Keys
            from shape in Shapes.Keys
            select new object[] { declared, shape };

        [Theory]
        [MemberData(nameof(DeclaredShapeNames))]
        public void TheTypedEntryPointMapsTheInstanceNotTheDeclaredType(string declared, string shape)
        {
            var view = DeclaredAs[declared](IgnoringPassword(), OrderHolding(Ann))!;

            Assert.Equal(7, view.Id);
            Assert.NotNull(view.Customer);
            Assert.Null(Shapes[shape](view).Password);
            Assert.Equal("ann", Shapes[shape](view).Name);
        }

        [Theory]
        [MemberData(nameof(DeclaredShapeNames))]
        public void MappingOntoAnExistingDestinationMapsTheInstanceNotTheDeclaredType(string declared, string shape)
        {
            var view = DeclaredOnto[declared](IgnoringPassword(), OrderHolding(Ann), new FncOrderView { Id = -1 });

            Assert.Equal(7, view.Id);
            Assert.NotNull(view.Customer);
            Assert.Null(Shapes[shape](view).Password);
            Assert.Equal("ann", Shapes[shape](view).Name);
        }

        public interface IFncBadge
        {
            string Name { get; }
        }

        public class FncGuard : FncUser, IFncBadge
        {
        }

        public class FncBadge : IFncBadge
        {
            public string Name { get; set; } = "";
        }

        [Fact]
        public void TheTypedEntryPointAppliesAPairToAnInstanceDeclaredAsObjectOrAnInterface()
        {
            var mapper = IgnoringPassword();
            var guard = new FncGuard { Name = "gil", Password = "hunter2" };

            var asObject = mapper.Map<object, FncUserView>(guard)!;
            var asInterface = mapper.Map<IFncBadge, FncUserView>(guard)!;
            var ontoExisting = mapper.Map<object, FncUserView>(guard, new FncUserView());

            Assert.All(new[] { asObject, asInterface, ontoExisting }, view =>
            {
                Assert.Equal("gil", view.Name);
                Assert.Null(view.Password);
            });
        }

        [Fact]
        public void TheTypedEntryPointReturnsTheIncludedDestinationForADerivedInstance()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().Include<FncAdmin, FncAdminView>();
                c.CreateMap<FncAdmin, FncAdminView>().ForMember(d => d.Password, o => o.Ignore());
            }).CreateMapper();

            var view = mapper.Map<FncUser, FncUserView>(new FncAdmin { Name = "root", Password = "hunter2", Level = 9 });

            var admin = Assert.IsType<FncAdminView>(view);
            Assert.Equal(9, admin.Level);
            Assert.Null(admin.Password);
        }

        /// <summary>
        /// A pair registered for a base class speaks for that class's members. A member only the
        /// derived instance has is not read through it, on any entry point.
        /// </summary>
        [Fact]
        public void APairForABaseClassReadsOnlyThatClassesMembers()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncAdminView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            FncAdmin Admin() => new() { Name = "root", Password = "hunter2", Level = 9 };

            var untyped = mapper.Map<FncAdminView>(Admin())!;
            var typed = mapper.Map<FncUser, FncAdminView>(Admin())!;
            var asObject = mapper.Map<object, FncAdminView>(Admin())!;
            var inPlace = mapper.Map<FncUser, FncAdminView>(Admin(), new FncAdminView());
            var nested = mapper.Map<FncSlot<FncAdminView>>(new FncSlot<FncUser> { Held = Admin() })!.Held!;

            Assert.All(new[] { untyped, typed, asObject, inPlace, nested }, view =>
            {
                Assert.Equal("root", view.Name);
                Assert.Equal(0, view.Level);
                Assert.Null(view.Password);
            });

            var toStruct = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncRankStruct>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();

            Assert.All(
                new[]
                {
                    toStruct.Map<FncRankStruct>(Admin()),
                    toStruct.Map<FncUser, FncRankStruct>(Admin()),
                    toStruct.Map<FncSlot<FncRankStruct>>(new FncSlot<FncUser> { Held = Admin() })!.Held,
                },
                rank =>
                {
                    Assert.Equal("root", rank.Name);
                    Assert.Equal(0, rank.Level);
                    Assert.Null(rank.Password);
                });
        }

        public struct FncRankStruct
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
            public int Level { get; set; }
        }

        /// <summary>
        /// With no pair for the instance at all, the typed entry points map what the instance
        /// holds, as <c>Map&lt;TDest&gt;(object)</c> does.
        /// </summary>
        [Fact]
        public void WithNoPairTheTypedEntryPointsMapTheInstancesOwnMembers()
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<FncPlain, FncPlainView>()).CreateMapper();
            FncAdmin Admin() => new() { Name = "root", Level = 9 };

            var untyped = mapper.Map<FncAdminView>(Admin())!;
            var typed = mapper.Map<FncUser, FncAdminView>(Admin())!;
            var inPlace = mapper.Map<FncUser, FncAdminView>(Admin(), new FncAdminView());

            Assert.All(new[] { untyped, typed, inPlace }, view =>
            {
                Assert.Equal("root", view.Name);
                Assert.Equal(9, view.Level);
            });
        }

        [Fact]
        public void AConverterRegisteredForTheDeclaredTypeStillConvertsTheInstance()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateConverter<IFncBadge, FncUserView>(s => new FncUserView { Name = "converted:" + s.Name })).CreateMapper();

            var view = mapper.Map<IFncBadge, FncUserView>(new FncGuard { Name = "gil", Password = "hunter2" })!;

            Assert.Equal("converted:gil", view.Name);
            Assert.Null(view.Password);
        }

        [Fact]
        public void MappingADerivedInstanceOntoAnExistingDestinationUsesTheBasePair()
        {
            var mapper = IgnoringPassword();
            FncAdmin Admin() => new() { Name = "root", Password = "hunter2", Level = 9 };

            var namedAsItself = mapper.Map<FncAdmin, FncUserView>(Admin(), new FncUserView());
            var namedAsItsBase = mapper.Map<FncUser, FncUserView>(Admin(), new FncUserView());

            Assert.All(new[] { namedAsItself, namedAsItsBase }, view =>
            {
                Assert.Equal("root", view.Name);
                Assert.Null(view.Password);
            });
        }

        /// <summary>
        /// A pair registered with <c>Include</c> builds its own destination type. Onto a
        /// destination that already exists it applies only when that destination is what it would
        /// have built, and the base pair applies otherwise.
        /// </summary>
        [Fact]
        public void AnIncludedPairAppliesOntoAnExistingDestinationOnlyWhenItCouldHaveBuiltIt()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().Include<FncAdmin, FncAdminView>().ForMember(d => d.Email, o => o.Ignore());
                c.CreateMap<FncAdmin, FncAdminView>().ForMember(d => d.Password, o => o.Ignore());
            }).CreateMapper();
            FncAdmin Admin() => new() { Name = "root", Password = "hunter2", Email = "root@example.test", Level = 9 };

            var ontoBase = mapper.Map<FncUser, FncUserView>(Admin(), new FncUserView());
            var ontoDerived = mapper.Map<FncAdmin, FncAdminView>(Admin(), new FncAdminView());

            // The object handed in decides, not the type it is named as.
            var namedAsBase = (FncAdminView)mapper.Map<FncUser, FncUserView>(Admin(), new FncAdminView());

            Assert.Equal("root", ontoBase.Name);
            Assert.Null(ontoBase.Email);
            Assert.Equal("root", ontoDerived.Name);
            Assert.Equal(9, ontoDerived.Level);
            Assert.Null(ontoDerived.Password);
            Assert.Equal("root", namedAsBase.Name);
            Assert.Equal(9, namedAsBase.Level);
            Assert.Null(namedAsBase.Password);
            Assert.Equal("root@example.test", namedAsBase.Email);
        }

        public class FncAgedView : FncUserView
        {
            public int Age { get; set; }
        }

        public class FncAncientView : FncAgedView
        {
        }

        /// <summary>
        /// The object handed in decides which pair applies, not which members are written. Those
        /// are the members of the type it was named as, so a pair for the base view does not
        /// start filling what a derived view adds.
        /// </summary>
        [Fact]
        public void MappingOntoADerivedDestinationWritesTheMembersOfTheTypeItWasNamedAs()
        {
            var withPair = IgnoringPassword();
            var withNone = new MapperConfiguration(c => c.CreateMap<FncPlain, FncPlainView>()).CreateMapper();
            FncUser User() => new() { Name = "ann", Password = "hunter2", Age = 41 };

            var throughThePair = (FncAgedView)withPair.Map<FncUser, FncUserView>(User(), new FncAgedView());
            var byConvention = (FncAgedView)withNone.Map<FncUser, FncUserView>(User(), new FncAgedView());
            var namedAsItself = withNone.Map(User(), new FncAgedView());
            var namedAsTheMiddle = withPair.Map<FncUser, FncAgedView>(User(), new FncAncientView());

            Assert.Equal("ann", throughThePair.Name);
            Assert.Null(throughThePair.Password);
            Assert.Equal(0, throughThePair.Age);
            Assert.Equal("ann", byConvention.Name);
            Assert.Equal(0, byConvention.Age);
            Assert.Equal(41, namedAsItself.Age);
            Assert.Equal(41, namedAsTheMiddle.Age);
            Assert.Null(namedAsTheMiddle.Password);
        }

        // A converter is registered for an exact destination type, and decimal? is not decimal.

        public class FncPay
        {
            public decimal Salary { get; set; }
            public int Grade { get; set; }
        }

        public class FncPayView
        {
            public decimal? Salary { get; set; }
            public int? Grade { get; set; }
        }

        public class FncPayroll
        {
            public FncPay? Lead { get; set; }
            public List<FncPay> Staff { get; set; } = new();
            public FncPay[] Temps { get; set; } = Array.Empty<FncPay>();
            public Dictionary<string, FncPay> ByDesk { get; set; } = new();
            public List<FncPay> Alumni { get; set; } = new();
        }

        public class FncPayrollView
        {
            public FncPayView? Lead { get; set; }
            public List<FncPayView> Staff { get; set; } = new();
            public FncPayView[] Temps { get; set; } = Array.Empty<FncPayView>();
            public Dictionary<string, FncPayView> ByDesk { get; set; } = new();
            public List<FncPayView> Alumni { get; } = new();
        }

        private static FncPay Pay() => new() { Salary = 9000m, Grade = 3 };

        private static FncPayroll Payroll() => new()
        {
            Lead = Pay(),
            Staff = { Pay() },
            Temps = new[] { Pay() },
            ByDesk = { ["a"] = Pay() },
            Alumni = { Pay() },
        };

        private static FncPayView PayAt(FncPayrollView view, string shape) => shape switch
        {
            "member" => view.Lead!,
            "List" => view.Staff.Single(),
            "array" => view.Temps.Single(),
            "dictionary value" => view.ByDesk["a"],
            "getter-only collection" => view.Alumni.Single(),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        [Theory]
        [InlineData("member")]
        [InlineData("List")]
        [InlineData("array")]
        [InlineData("dictionary value")]
        [InlineData("getter-only collection")]
        public void AConverterToANullableValueAppliesWhenItsMemberIsNested(string shape)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateConverter<decimal, decimal?>(salary => null);
                c.CreateConverter<int, int?>(grade => grade * 10);
            }).CreateMapper();

            var topLevel = mapper.Map<FncPayView>(Pay())!;
            var constructed = PayAt(mapper.Map<FncPayrollView>(Payroll())!, shape);
            var inPlace = PayAt(mapper.Map(Payroll(), new FncPayrollView()), shape);

            Assert.All(new[] { topLevel, constructed, inPlace }, view =>
            {
                Assert.Null(view.Salary);
                Assert.Equal(30, view.Grade);
            });
        }

        // A struct destination. Every pass after construction was handed a copy of it, so a pair
        // with a CreateMap came back all default, at the top level and nested.

        public struct FncUserStruct
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
            public string? Display { get; set; }
        }

        public record struct FncUserRecordStruct(string? Name, string? Password, string? Display);

        public class FncTeam
        {
            public FncUser? Lead { get; set; }
            public List<FncUser> Members { get; set; } = new();
            public FncUser[] Reserves { get; set; } = Array.Empty<FncUser>();
            public Dictionary<string, FncUser> ByRole { get; set; } = new();
        }

        public class FncTeamView<TView>
            where TView : struct
        {
            public TView Lead { get; set; }
            public List<TView> Members { get; set; } = new();
            public TView[] Reserves { get; set; } = Array.Empty<TView>();
            public Dictionary<string, TView> ByRole { get; set; } = new();
        }

        private static FncTeam Team(Func<FncUser> user) => new()
        {
            Lead = user(),
            Members = { user() },
            Reserves = new[] { user() },
            ByRole = { ["owner"] = user() },
        };

        private static TView StructAt<TView>(IMapper mapper, string shape)
            where TView : struct => shape switch
            {
                "top level" => mapper.Map<TView>(Ann()),
                "typed top level" => mapper.Map<FncUser, TView>(Ann()),
                "top level list" => mapper.Map<List<TView>>(new[] { Ann() })!.Single(),
                "member" => mapper.Map<FncTeamView<TView>>(Team(Ann))!.Lead,
                "List" => mapper.Map<FncTeamView<TView>>(Team(Ann))!.Members.Single(),
                "array" => mapper.Map<FncTeamView<TView>>(Team(Ann))!.Reserves.Single(),
                "dictionary value" => mapper.Map<FncTeamView<TView>>(Team(Ann))!.ByRole["owner"],
                "member, onto an existing destination" => mapper.Map(Team(Ann), new FncTeamView<TView>()).Lead,
                "List, onto an existing destination" => mapper.Map(Team(Ann), new FncTeamView<TView>()).Members.Single(),
                _ => throw new ArgumentOutOfRangeException(nameof(shape)),
            };

        public static IEnumerable<object[]> StructShapeNames() => new[]
        {
            "top level", "typed top level", "top level list", "member", "List", "array", "dictionary value",
            "member, onto an existing destination", "List, onto an existing destination",
        }.Select(name => new object[] { name });

        [Theory]
        [MemberData(nameof(StructShapeNames))]
        public void AStructPairMapsThroughItsConfigurationWhereverItSits(string shape)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserStruct>()
                    .ForMember(d => d.Password, o => o.Ignore())
                    .ForMember(d => d.Display, o => o.MapFrom(s => s.Name + "!"));
                c.CreateMap<FncUser, FncUserRecordStruct>()
                    .ForMember(d => d.Password, o => o.Ignore())
                    .ForMember(d => d.Display, o => o.MapFrom(s => s.Name + "!"));
            }).CreateMapper();

            var plain = StructAt<FncUserStruct>(mapper, shape);
            var record = StructAt<FncUserRecordStruct>(mapper, shape);

            Assert.Equal("ann", plain.Name);
            Assert.Null(plain.Password);
            Assert.Equal("ann!", plain.Display);
            Assert.Equal(new FncUserRecordStruct("ann", null, "ann!"), record);
        }

        [Theory]
        [MemberData(nameof(StructShapeNames))]
        public void AStructPairWithNothingConfiguredStillMapsItsMembers(string shape)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserStruct>();
                c.CreateMap<FncUser, FncUserRecordStruct>();
            }).CreateMapper();

            var plain = StructAt<FncUserStruct>(mapper, shape);
            var record = StructAt<FncUserRecordStruct>(mapper, shape);

            Assert.Equal("ann", plain.Name);
            Assert.Equal("hunter2", plain.Password);
            Assert.Equal(new FncUserRecordStruct("ann", "hunter2", null), record);
        }

        [Fact]
        public void HooksOnAStructPairRunOncePerValue()
        {
            var before = 0;
            var after = 0;
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncUserStruct>().BeforeMap((s, d) => before++).AfterMap((s, d) => after++)).CreateMapper();

            mapper.Map<FncTeamView<FncUserStruct>>(Team(Ann));

            Assert.Equal(4, before);
            Assert.Equal(4, after);
        }

        /// <summary>
        /// The convention pass has no rule for a struct member of another type and leaves it at
        /// its default. That still holds for an instance no pair applies to.
        /// </summary>
        [Fact]
        public void AStructMemberWhoseInstanceHasNoPairIsLeftAtItsDefault()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncAdmin, FncUserStruct>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();

            var ofAUser = mapper.Map<FncTeamView<FncUserStruct>>(new FncTeam { Lead = Ann() })!;
            var ofAnAdmin = mapper.Map<FncTeamView<FncUserStruct>>(new FncTeam { Lead = new FncAdmin { Name = "root", Password = "hunter2" } })!;

            Assert.Equal(default, ofAUser.Lead);
            Assert.Equal("root", ofAnAdmin.Lead.Name);
            Assert.Null(ofAnAdmin.Lead.Password);
        }

        // A pair from a type to itself, on a graph that points back at itself.

        public class FncNode
        {
            public string Name { get; set; } = "";
            public string? Secret { get; set; }
            public FncNode? Parent { get; set; }
            public List<FncNode> Children { get; set; } = new();
        }

        private static FncNode Tree(int children)
        {
            var root = new FncNode { Name = "root", Secret = "s" };
            for (var i = 0; i < children; i++)
            {
                root.Children.Add(new FncNode { Name = "child " + i, Secret = "s", Parent = root });
            }

            return root;
        }

        /// <summary>
        /// A self map that copies each node at most <paramref name="limit"/> times in all. The
        /// hook throws past the limit, because a mapper that copies a node once for every path
        /// that leads to it does not come back to be asserted on.
        /// </summary>
        private static IMapper CopyingNodes(int limit, Action copied) =>
            new MapperConfiguration(c => c.CreateMap<FncNode, FncNode>()
                .ForMember(d => d.Secret, o => o.Ignore())
                .BeforeMap((s, d) =>
                {
                    copied();
                    if (--limit < 0) throw new InvalidOperationException("A node was copied more than once.");
                })).CreateMapper();

        [Theory]
        [InlineData(3)]
        [InlineData(50)]
        [InlineData(1000)]
        public void ASelfMapCopiesEachNodeOfATreeWithParentPointersOnce(int children)
        {
            var copies = 0;
            var mapper = CopyingNodes(children + 1, () => copies++);
            var root = Tree(children);

            var copy = mapper.Map<FncNode>(root)!;

            Assert.Equal(children + 1, copies);
            Assert.NotSame(root, copy);
            Assert.Null(copy.Secret);
            Assert.Null(copy.Parent);
            Assert.Equal(root.Children.Select(child => child.Name), copy.Children.Select(child => child.Name));
            Assert.All(copy.Children, child =>
            {
                Assert.Same(copy, child.Parent);
                Assert.Null(child.Secret);
                Assert.Empty(child.Children);
            });
            Assert.DoesNotContain(copy.Children, child => root.Children.Contains(child));
            Assert.Equal("s", root.Children[0].Secret);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(50)]
        [InlineData(1000)]
        public void ASelfMapOntoAnExistingRootGivesEveryChildThatRootAsItsParent(int children)
        {
            var copies = 0;
            var mapper = CopyingNodes(children + 1, () => copies++);
            var root = Tree(children);
            var destination = new FncNode();

            var result = mapper.Map(root, destination);

            Assert.Same(destination, result);
            Assert.Equal(children + 1, copies);
            Assert.Equal("root", destination.Name);
            Assert.Null(destination.Secret);
            Assert.Equal(children, destination.Children.Count);
            Assert.All(destination.Children, child =>
            {
                Assert.Same(destination, child.Parent);
                Assert.Null(child.Secret);
            });
        }

        [Fact]
        public void ASelfMapCopiesAChainLinkedBothWaysOnce()
        {
            var copies = 0;
            var mapper = CopyingNodes(100, () => copies++);
            var first = new FncNode { Name = "0", Secret = "s" };
            var last = first;
            for (var i = 1; i < 100; i++)
            {
                var next = new FncNode { Name = i.ToString(), Secret = "s", Parent = last };
                last.Children.Add(next);
                last = next;
            }

            var copy = mapper.Map<FncNode>(first)!;

            Assert.Equal(100, copies);
            var length = 1;
            for (var at = copy; at.Children.Count > 0; at = at.Children[0])
            {
                Assert.Same(at, at.Children[0].Parent);
                Assert.Null(at.Secret);
                length++;
            }

            Assert.Equal(100, length);
        }

        [Fact]
        public void TwoSelfMapsCopyACycleBetweenTheirTypesOnce()
        {
            var buyers = 0;
            var purchases = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncBuyer, FncBuyer>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => buyers++);
                c.CreateMap<FncPurchase, FncPurchase>().AfterMap((s, d) =>
                {
                    if (++purchases > 3) throw new InvalidOperationException("A purchase was copied more than once.");
                });
            }).CreateMapper();
            var buyer = new FncBuyer { Name = "ann", Password = "hunter2" };
            for (var id = 1; id <= 3; id++) buyer.Purchases.Add(new FncPurchase { Id = id, Buyer = buyer });

            var copy = mapper.Map<FncBuyer>(buyer)!;

            Assert.Equal(1, buyers);
            Assert.Equal(3, purchases);
            Assert.Null(copy.Password);
            Assert.Equal(new[] { 1, 2, 3 }, copy.Purchases.Select(purchase => purchase.Id));
            Assert.All(copy.Purchases, purchase => Assert.Same(copy, purchase.Buyer));
        }

        /// <summary>
        /// The copies are kept for one call. An instance reached twice in that call is one object
        /// in the result, as it was in the source, and the next call starts again.
        /// </summary>
        [Fact]
        public void ASelfMapCopiesAnInstanceReferencedTwiceOncePerCall()
        {
            var copies = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUser>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => copies++);
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var shared = Ann();
            var box = new FncBox { Owner = shared, Members = { shared }, Named = { ["a"] = shared }, Guests = { shared } };

            var copy = mapper.Map<FncBoxCopy>(box)!;
            var again = mapper.Map<FncBoxCopy>(box)!;

            Assert.Equal(2, copies);
            Assert.NotSame(shared, copy.Owner);
            Assert.Null(copy.Owner!.Password);
            Assert.Same(copy.Owner, copy.Members.Single());
            Assert.Same(copy.Owner, copy.Named["a"]);
            Assert.Same(copy.Owner, copy.Guests.Single());
            Assert.NotSame(copy.Owner, again.Owner);
        }

        // Guards on the paths above. Each of these was a branch no test would have missed.

        public class FncGrowing<T>
        {
            public T? Value { get; set; }
            public FncGrowing<List<T>>? Next { get; set; }
        }

        public class FncGrowingView<T>
        {
            public T? Value { get; set; }
            public FncGrowingView<List<T>>? Next { get; set; }
        }

        /// <summary>
        /// A generic type that holds a larger instance of itself has no last type to visit. The
        /// search for a configured pair under it walked 4,096 of them before it answered.
        /// </summary>
        [Fact]
        public void ADestinationThatNeverRunsOutOfNewTypesMapsWithoutWalkingThemAll()
        {
            var mapper = IgnoringPassword();
            var source = new FncGrowing<int> { Value = 5, Next = new FncGrowing<List<int>> { Value = new List<int> { 6 } } };

            var before = GC.GetAllocatedBytesForCurrentThread();
            var view = mapper.Map<FncGrowingView<int>>(source)!;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(5, view.Value);
            Assert.Equal(6, view.Next!.Value!.Single());
            Assert.Null(view.Next.Next);
            Assert.True(allocated < FirstMapOfAGrowingTypeBudget, $"The first map allocated {allocated} B, budget {FirstMapOfAGrowingTypeBudget} B");
        }

        // Measured 105 KB on .NET 8 and on .NET 10, nearly all of it compiling the two maps. With
        // the walk of 4,096 types it measured 12.5 MB.
        private const long FirstMapOfAGrowingTypeBudget = 500_000;

        private static int Levels(FncLinkView? view)
        {
            var levels = 0;
            for (var at = view; at != null; at = at.Next) levels++;
            return levels;
        }

        [Fact]
        public void ACycleStopsAtTheSameLevelOntoAnExistingDestinationAsOntoANewOne()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncLink, FncLinkView>().ForMember(d => d.Secret, o => o.Ignore())).CreateMapper();
            var link = new FncLink { Value = 1, Secret = "s" };
            link.Next = link;

            var constructed = Levels(mapper.Map<FncLinkView>(link));
            var inPlace = Levels(mapper.Map(link, new FncLinkView()));

            Assert.Equal(1, constructed);
            Assert.Equal(constructed, inPlace);
        }

        public class FncCache
        {
            public FncUser? Owner { get; set; }
            public List<FncUserView> Recent { get; set; } = new();
        }

        public class FncCacheCopy
        {
            public FncUserView? Owner { get; set; }
            public List<FncUserView> Recent { get; set; } = new();
        }

        [Fact]
        public void AListOfADestinationTypeWithNoMapFromThatTypeIsStillTheSameList()
        {
            var mapper = IgnoringPassword();
            var cache = new FncCache { Owner = Ann(), Recent = { new FncUserView { Name = "seen" } } };

            var copy = mapper.Map<FncCacheCopy>(cache)!;

            Assert.Null(copy.Owner!.Password);
            Assert.Same(cache.Recent, copy.Recent);
        }

        public class FncArchive
        {
            public string Title { get; set; } = "";
            public List<FncUser> Sealed { get; set; } = new();
        }

        public class FncArchiveView
        {
            public string Title { get; set; } = "";
            public ICollection<FncUserView> Sealed { get; } = Array.AsReadOnly(new[] { new FncUserView { Name = "kept" } });
        }

        [Fact]
        public void AReadOnlyCollectionWithNoSetterIsLeftAsItIs()
        {
            var mapper = IgnoringPassword();

            var view = mapper.Map<FncArchiveView>(new FncArchive { Title = "2026", Sealed = { Ann() } })!;
            var inPlace = mapper.Map(new FncArchive { Title = "2026", Sealed = { Ann() } }, new FncArchiveView());

            Assert.All(new[] { view, inPlace }, archive =>
            {
                Assert.Equal("2026", archive.Title);
                Assert.Equal("kept", archive.Sealed.Single().Name);
            });
        }

        public class FncUserViewBag : List<FncUserView>
        {
        }

        public class FncCrate
        {
            public List<FncUser> Packers { get; set; } = new();
        }

        public class FncCrateView
        {
            public List<FncUserView> Packers { get; } = new();
        }

        public class FncBin
        {
            public List<FncUser> Loaders { get; set; } = new();
        }

        public class FncBinView
        {
            public FncUserViewBag Loaders { get; } = new();
        }

        public class FncDepot
        {
            public FncCrate? Crate { get; set; }
            public FncBin? Bin { get; set; }
        }

        public class FncDepotView
        {
            public FncCrateView? Crate { get; set; }
            public FncBinView? Bin { get; set; }
        }

        /// <summary>
        /// The only way from the depot to the user pair is a collection with no setter on a pair
        /// nothing configures, once as a list and once as a class that derives from one.
        /// </summary>
        [Fact]
        public void ACollectionWithNoSetterTwoLevelsDownAppliesNestedConfiguration()
        {
            var mapper = IgnoringPassword();
            var depot = new FncDepot { Crate = new FncCrate { Packers = { Ann() } }, Bin = new FncBin { Loaders = { Ann() } } };

            var constructed = mapper.Map<FncDepotView>(depot)!;
            var inPlace = mapper.Map(depot, new FncDepotView());

            Assert.All(new[] { constructed, inPlace }, view =>
            {
                Assert.Equal("ann", view.Crate!.Packers.Single().Name);
                Assert.Null(view.Crate.Packers.Single().Password);
                Assert.Equal("ann", view.Bin!.Loaders.Single().Name);
                Assert.Null(view.Bin.Loaders.Single().Password);
            });
        }

        public class FncCrew : List<string>
        {
            public FncUser? Lead { get; set; }
        }

        public class FncCrewView : List<string>
        {
            public FncCrewView()
            {
            }

            public FncCrewView(IEnumerable<string> names)
                : base(names)
            {
            }

            public FncUserView? Lead { get; set; }
        }

        /// <summary>
        /// A collection class nothing configures is built by the core through the constructor
        /// that takes its elements, and its members then go through the configuration.
        /// </summary>
        [Fact]
        public void ACollectionClassWithAConfiguredMemberKeepsItsElements()
        {
            var mapper = IgnoringPassword();
            var crew = new FncCrew { Lead = Ann() };
            crew.Add("deck");
            crew.Add("engine");

            var view = mapper.Map<FncCrewView>(crew)!;

            Assert.Equal(new[] { "deck", "engine" }, view);
            Assert.Equal("ann", view.Lead!.Name);
            Assert.Null(view.Lead.Password);
        }

        public class FncPeer
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public List<FncPeer> Peers { get; set; } = new();
        }

        public struct FncPeerStruct
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
            public List<FncPeerStruct>? Peers { get; set; }
        }

        [Fact]
        public void ACycleThroughAStructPairStops()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncPeer, FncPeerStruct>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            var ann = new FncPeer { Name = "ann", Password = "hunter2" };
            var bea = new FncPeer { Name = "bea", Password = "hunter2", Peers = { ann } };
            ann.Peers.Add(bea);

            var view = mapper.Map<FncPeerStruct>(ann);

            var levels = new List<FncPeerStruct>();
            for (FncPeerStruct? at = view; at != null; at = at.Value.Peers?.Count > 0 ? at.Value.Peers[0] : null)
            {
                levels.Add(at.Value);
            }

            // A struct cannot be null, so the element where the cycle stops is a default one.
            var stop = levels[levels.Count - 1];
            Assert.Null(stop.Name);
            Assert.Null(stop.Password);
            Assert.Null(stop.Peers);

            for (var i = 0; i < levels.Count - 1; i++)
            {
                Assert.Equal(i % 2 == 0 ? "ann" : "bea", levels[i].Name);
                Assert.Null(levels[i].Password);
            }

            // Past the ceiling the mapper looks for an instance it has already seen on the way
            // down, and this cycle takes two more levels to show it one. Measured: 34 mapped.
            Assert.InRange(levels.Count - 1, 2, Mapper.MaxDepth + 3);
        }

        [Fact]
        public void AMemberWhoseInstanceHasNoPairIsSharedEvenWhenADerivedTypeHasOne()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncAdmin, FncUser>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var ofAUser = new FncBox { Owner = Ann() };
            var ofAnAdmin = new FncBox { Owner = new FncAdmin { Name = "root", Password = "hunter2" } };

            var shared = mapper.Map<FncBoxCopy>(ofAUser)!.Owner;
            var mapped = mapper.Map<FncBoxCopy>(ofAnAdmin)!.Owner!;

            Assert.Same(ofAUser.Owner, shared);
            Assert.NotSame(ofAnAdmin.Owner, mapped);
            Assert.Equal("root", mapped.Name);
            Assert.Null(mapped.Password);
        }

        [Fact]
        public void APairFromAnInterfaceAppliesToAMemberDeclaredAsAClassThatDoesNotImplementIt()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<IFncBadge, FncUser>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncBox, FncBoxCopy>();
            }).CreateMapper();
            var box = new FncBox { Owner = new FncGuard { Name = "gil", Password = "hunter2" } };

            var owner = mapper.Map<FncBoxCopy>(box)!.Owner!;

            Assert.NotSame(box.Owner, owner);
            Assert.Equal("gil", owner.Name);
            Assert.Null(owner.Password);
        }

        public class FncGate
        {
            public IFncBadge? Keeper { get; set; }
        }

        public class FncGateCopy
        {
            public IFncBadge? Keeper { get; set; }
        }

        [Fact]
        public void APairToAnInterfaceAppliesToAMemberDeclaredAsThatInterface()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, IFncBadge>().ConstructUsing(s => new FncBadge { Name = "badge:" + s.Name })).CreateMapper();
            var gate = new FncGate { Keeper = new FncGuard { Name = "gil", Password = "hunter2" } };

            var keeper = mapper.Map<FncGateCopy>(gate)!.Keeper;

            Assert.Equal("badge:gil", Assert.IsType<FncBadge>(keeper).Name);
        }

        [Fact]
        public void AMemberOfTheSameTypeTheParentDecidesIsNotMappedThroughTheSelfMap()
        {
            var copies = 0;
            var chosen = new FncUser { Name = "from the box pair" };
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUser>().AfterMap((s, d) => copies++);
                c.CreateMap<FncBox, FncBoxCopy>()
                    .ForMember(d => d.Owner, o => o.Ignore())
                    .ForMember(d => d.Members, o => o.ResolveUsing(s => new List<FncUser> { chosen }));
            }).CreateMapper();

            var copy = mapper.Map<FncBoxCopy>(Box())!;

            Assert.Null(copy.Owner);
            Assert.Same(chosen, copy.Members.Single());
            Assert.Equal(2, copies);
        }

        [Fact]
        public void AConstructUsingOnAPairThatHoldsAConfiguredPairReturnsWhatItBuilt()
        {
            var calls = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().AfterMap((s, d) => calls++);
                c.CreateMap<FncShipment, FncShipmentView>().ConstructUsing(s => new FncShipmentView { Carrier = "built:" + s.Carrier });
            }).CreateMapper();

            var view = mapper.Map<FncShipmentView>(new FncShipment { Carrier = "post", Receiver = Ann() })!;

            Assert.Equal("built:post", view.Carrier);
            Assert.Null(view.Receiver);
            Assert.Equal(0, calls);
        }

        /// <summary>
        /// A condition on the parent's member is asked before the member is mapped. Building a new
        /// destination used to map the nested pair first, run its hooks and then discard it, where
        /// mapping onto an existing destination ran none.
        /// </summary>
        [Fact]
        public void AFalseConditionOnTheParentMemberMapsNothingAndRunsNoNestedHook()
        {
            var hooks = 0;
            var asked = 0;
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().BeforeMap((s, d) => hooks++).AfterMap((s, d) => hooks++);
                c.CreateMap<FncEnvelope, FncEnvelopeView>()
                    .ForMember(d => d.Owner, o => o.Condition(s => s.Label == "open"))
                    .ForMember(d => d.Copies, o => o.Condition(s =>
                    {
                        asked++;
                        return s.Label == "open";
                    }));
            }).CreateMapper();
            FncEnvelope Envelope(string label) => new() { Label = label, Owner = Ann(), Copies = { Ann(), Ann() } };

            var skipped = mapper.Map<FncEnvelopeView>(Envelope("sealed"))!;
            var skippedInPlace = mapper.Map(Envelope("sealed"), new FncEnvelopeView());

            Assert.Equal(0, hooks);
            Assert.Equal(2, asked);
            Assert.Equal("sealed", skipped.Label);
            Assert.Null(skipped.Owner);
            Assert.Null(skippedInPlace.Owner);
            Assert.Empty(skippedInPlace.Copies);

            var mapped = mapper.Map<FncEnvelopeView>(Envelope("open"))!;

            Assert.Equal(6, hooks);
            Assert.Equal(3, asked);
            Assert.Equal("ann", mapped.Owner!.Name);
            Assert.Equal(2, mapped.Copies.Count);
        }

        /// <summary>Runs on a thread no earlier map has touched, so what a call leaves behind shows.</summary>
        /// <param name="body">What to run.</param>
        /// <param name="maxStackSize">The thread's stack in bytes, or zero for the default.</param>
        private static void OnANewThread(Action body, int maxStackSize = 0)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    body();
                }
                catch (Exception e)
                {
                    failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
                }
            }, maxStackSize);

            thread.Start();
            thread.Join();
            failure?.Throw();
        }

        [Fact]
        public void ACallThatStopsAtTheCeilingOrThrowsLeavesTheLevelCountWhereItWas()
        {
            var failing = false;
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncLink, FncLinkView>()
                    .ForMember(d => d.Secret, o => o.Ignore())
                    .BeforeMap((s, d) =>
                    {
                        if (failing && s.Value == 5) throw new InvalidOperationException("stop");
                    })).CreateMapper();
            var cycle = new FncLink { Value = 1, Secret = "s" };
            cycle.Next = cycle;
            var chain = new FncLink { Value = 5 };
            for (var value = 4; value >= 1; value--) chain = new FncLink { Value = value, Next = chain };

            OnANewThread(() =>
            {
                var clean = Levels(mapper.Map<FncLinkView>(cycle));
                Assert.Equal(1, clean);

                Assert.Equal(clean, Levels(mapper.Map<FncLinkView>(cycle)));
                Assert.Equal(clean, Levels(mapper.Map(cycle, new FncLinkView())));

                failing = true;
                Assert.Throws<InvalidOperationException>(() => mapper.Map<FncLinkView>(chain));
                Assert.Throws<InvalidOperationException>(() => mapper.Map<FncLink, FncLinkView>(chain));
                Assert.Throws<InvalidOperationException>(() => mapper.Map(chain, new FncLinkView()));
                failing = false;

                Assert.Equal(clean, Levels(mapper.Map<FncLinkView>(cycle)));
                Assert.Equal(clean, Levels(mapper.Map(cycle, new FncLinkView())));
                Assert.Equal(5, Levels(mapper.Map<FncLinkView>(chain)));
            });
        }

        [Fact]
        public void ASelfMapThatThrowsLeavesNoCopyBehindForTheNextCall()
        {
            var failing = true;
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .ForMember(d => d.Secret, o => o.Ignore())
                    .AfterMap((s, d) =>
                    {
                        if (failing && s.Parent != null) throw new InvalidOperationException("stop");
                    })).CreateMapper();
            var root = Tree(3);

            OnANewThread(() =>
            {
                Assert.Throws<InvalidOperationException>(() => mapper.Map<FncNode>(root));
                Assert.Throws<InvalidOperationException>(() => mapper.Map<FncNode, FncNode>(root));
                Assert.Throws<InvalidOperationException>(() => mapper.Map(root, new FncNode()));
                failing = false;

                // The copy of the root a failed call had started is not handed to the next one.
                var copy = mapper.Map<FncNode>(root)!;
                Assert.Equal(3, copy.Children.Count);
                Assert.All(copy.Children, child => Assert.Same(copy, child.Parent));
                Assert.Null(copy.Secret);

                var onto = mapper.Map(root, new FncNode());
                Assert.Equal(3, onto.Children.Count);
                Assert.All(onto.Children, child => Assert.Same(onto, child.Parent));
                Assert.NotSame(copy, mapper.Map<FncNode>(root));
            });
        }

        /// <summary>
        /// A hook that catches the failure of a <c>Map</c> it made does not leave that call's
        /// half-built copy for the call it is running in.
        /// </summary>
        [Theory]
        [InlineData("constructing")]
        [InlineData("in place")]
        public void AFailedMapCaughtInsideAHookLeavesNoCopyForTheOuterCall(string inner)
        {
            IMapper mapper = null!;
            var failing = true;
            var tried = false;
            mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .ForMember(d => d.Secret, o => o.Condition(s => false))
                    .BeforeMap((s, d) =>
                    {
                        if (s.Name != "root" || tried) return;
                        tried = true;

                        try
                        {
                            if (inner == "in place") mapper.Map(s.Children[0], new FncNode());
                            else mapper.Map<FncNode, FncNode>(s.Children[0]);
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    })
                    .AfterMap((s, d) =>
                    {
                        if (failing && s.Name == "leaf")
                        {
                            failing = false;
                            throw new InvalidOperationException("stop");
                        }
                    })).CreateMapper();
            var root = Tree(2);
            root.Children[0].Children.Add(new FncNode { Name = "twig", Secret = "s", Parent = root.Children[0] });
            root.Children[0].Children.Add(new FncNode { Name = "leaf", Secret = "s", Parent = root.Children[0] });

            var copy = mapper.Map<FncNode, FncNode>(root)!;

            Assert.True(tried);
            Assert.False(failing);
            Assert.Null(copy.Children[0].Secret);
            Assert.Equal(2, copy.Children[0].Children.Count);

            // The twig was finished before the leaf failed, and its copy pointed at the copy
            // that was given up.
            Assert.All(copy.Children[0].Children, child => Assert.Same(copy.Children[0], child.Parent));
            Assert.Same(copy, copy.Children[0].Parent);
        }

        /// <summary>A failed map takes back its own copies and leaves the ones made before it.</summary>
        [Fact]
        public void AFailedMapCaughtInsideAHookLeavesTheCopiesMadeBeforeIt()
        {
            IMapper mapper = null!;
            var stray = new FncNode { Name = "stray" };
            mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .BeforeMap((s, d) =>
                    {
                        if (s.Name != "child 1") return;

                        try
                        {
                            mapper.Map<FncNode, FncNode>(stray);
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    })
                    .AfterMap((s, d) =>
                    {
                        if (s.Name == "stray") throw new InvalidOperationException("stop");
                    })).CreateMapper();
            var root = Tree(2);
            root.Children[1].Children.Add(root.Children[0]);

            var copy = mapper.Map<FncNode, FncNode>(root)!;

            Assert.Same(copy.Children[0], Assert.Single(copy.Children[1].Children));
        }

        public class FncGrove
        {
            public FncNode? Root { get; set; }
        }

        public class FncGroveView
        {
            public FncNode? Root { get; set; }
        }

        /// <summary>The same from a hook of a parent pair, where the failed copy was the first of the call.</summary>
        [Fact]
        public void AFailedMapCaughtInAParentsHookLeavesNoCopyForItsMember()
        {
            IMapper mapper = null!;
            var failing = true;
            mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncGrove, FncGroveView>().BeforeMap((s, d) =>
                {
                    try
                    {
                        mapper.Map<FncNode, FncNode>(s.Root);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                });
                c.CreateMap<FncNode, FncNode>()
                    .ForMember(d => d.Secret, o => o.Condition(s => false))
                    .AfterMap((s, d) =>
                    {
                        if (failing && s.Name == "child 1")
                        {
                            failing = false;
                            throw new InvalidOperationException("stop");
                        }
                    });
            }).CreateMapper();

            var view = mapper.Map<FncGroveView>(new FncGrove { Root = Tree(2) })!;

            Assert.False(failing);
            Assert.Null(view.Root!.Secret);
            Assert.Equal(2, view.Root.Children.Count);
            Assert.All(view.Root.Children, child =>
            {
                Assert.Same(view.Root, child.Parent);
                Assert.Null(child.Secret);
            });
        }

        // Which pair applies when more than one fits.

        public class FncPerson
        {
            public string? Name { get; set; }
        }

        public interface IFncMember
        {
            string? Name { get; }
            string? Password { get; }
        }

        public class FncMember : FncPerson, IFncMember
        {
            public string? Password { get; set; }
        }

        public class FncOwner : FncMember
        {
            public string? Level { get; set; }
        }

        public class FncCard
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
            public string? Level { get; set; }
            public string? Pair { get; set; }
        }

        public class FncGoldCard : FncCard
        {
            public string? Extra { get; set; }
        }

        public class FncSilverCard : FncCard
        {
        }

        public class FncSlot<T>
        {
            public T? Held { get; set; }
        }

        public class FncRack<T>
        {
            public List<T> Held { get; } = new();
        }

        private static readonly Action<IMapperConfigurationExpression> PersonPair =
            c => c.CreateMap<FncPerson, FncCard>().AfterMap((s, d) => d.Pair = "Person");

        private static readonly Action<IMapperConfigurationExpression> MemberPairIgnoring =
            c => c.CreateMap<FncMember, FncCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "Member");

        private static readonly Action<IMapperConfigurationExpression> MemberPair =
            c => c.CreateMap<FncMember, FncCard>().AfterMap((s, d) => d.Pair = "Member");

        private static readonly Action<IMapperConfigurationExpression> InterfacePair =
            c => c.CreateMap<IFncMember, FncCard>().AfterMap((s, d) => d.Pair = "IMember");

        private static readonly Action<IMapperConfigurationExpression> InterfacePairIgnoring =
            c => c.CreateMap<IFncMember, FncCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "IMember");

        /// <summary>The same pairs, registered in the order given or in the opposite one.</summary>
        private static IMapper Registered(bool reversed, params Action<IMapperConfigurationExpression>[] pairs) =>
            new MapperConfiguration(c =>
            {
                foreach (var pair in reversed ? Enumerable.Reverse(pairs) : pairs) pair(c);
            }).CreateMapper();

        private static FncOwner Owner() => new() { Name = "ann", Password = "hunter2", Level = "root" };

        private static FncCard ThroughAListWithNoSetter(IMapper mapper)
        {
            var rack = new FncRack<FncMember>();
            rack.Held.Add(Owner());

            return mapper.Map<FncRack<FncCard>>(rack)!.Held[0];
        }

        /// <summary>Every way an owner reaches a card, by the type the caller named for it.</summary>
        private static IEnumerable<(string Door, Func<IMapper, FncCard> Map)> Doors(string named)
        {
            if (named == "none")
            {
                yield return ("Map<TDest>(object)", m => m.Map<FncCard>(Owner())!);
                yield return ("Map<object, TDest>", m => m.Map<object, FncCard>(Owner())!);
                yield return ("Map<FncOwner, TDest>", m => m.Map<FncOwner, FncCard>(Owner())!);
                yield return ("in place, object", m => m.Map<object, FncCard>(Owner(), new FncCard()));
                yield return ("in place, FncOwner", m => m.Map(Owner(), new FncCard()));
                yield return ("member declared object", m => m.Map<FncSlot<FncCard>>(new FncSlot<object> { Held = Owner() })!.Held!);
                yield return ("list of object", m => m.Map<List<FncCard>>(new List<object> { Owner() })![0]);
            }
            else if (named == "person")
            {
                yield return ("Map<FncPerson, TDest>", m => m.Map<FncPerson, FncCard>(Owner())!);
                yield return ("in place, FncPerson", m => m.Map<FncPerson, FncCard>(Owner(), new FncCard()));
                yield return ("member declared FncPerson", m => m.Map<FncSlot<FncCard>>(new FncSlot<FncPerson> { Held = Owner() })!.Held!);
                yield return ("list of FncPerson", m => m.Map<List<FncCard>>(new List<FncPerson> { Owner() })![0]);
            }
            else if (named == "member")
            {
                yield return ("Map<FncMember, TDest>", m => m.Map<FncMember, FncCard>(Owner())!);
                yield return ("in place, FncMember", m => m.Map<FncMember, FncCard>(Owner(), new FncCard()));
                yield return ("member declared FncMember", m => m.Map<FncSlot<FncCard>>(new FncSlot<FncMember> { Held = Owner() })!.Held!);
                yield return ("list of FncMember", m => m.Map<List<FncCard>>(new List<FncMember> { Owner() })![0]);
                yield return ("array of FncMember", m => m.Map<FncCard[]>(new FncMember[] { Owner() })![0]);
                yield return ("dictionary of FncMember", m => m.Map<Dictionary<string, FncCard>>(new Dictionary<string, FncMember> { ["a"] = Owner() })!["a"]);
                yield return ("list member of FncMember", m => m.Map<FncSlot<List<FncCard>>>(new FncSlot<List<FncMember>> { Held = new() { Owner() } })!.Held![0]);
                yield return ("list with no setter of FncMember", ThroughAListWithNoSetter);
            }
            else
            {
                yield return ("Map<IFncMember, TDest>", m => m.Map<IFncMember, FncCard>(Owner())!);
                yield return ("in place, IFncMember", m => m.Map<IFncMember, FncCard>(Owner(), new FncCard()));
                yield return ("member declared IFncMember", m => m.Map<FncSlot<FncCard>>(new FncSlot<IFncMember> { Held = Owner() })!.Held!);
                yield return ("list of IFncMember", m => m.Map<List<FncCard>>(new List<IFncMember> { Owner() })![0]);
            }
        }

        private static readonly string[] EveryName = { "none", "person", "member", "interface" };

        private static void AssertEvery(IMapper mapper, string[] named, string pair, string? password)
        {
            foreach (var name in named)
            {
                foreach (var (door, map) in Doors(name))
                {
                    var card = map(mapper);

                    Assert.True(pair == card.Pair, $"{door}: pair {card.Pair ?? "none"}, expected {pair}");
                    Assert.True(password == card.Password, $"{door}: password {card.Password ?? "null"}");
                    Assert.Equal("ann", card.Name);
                    Assert.Null(card.Level);
                }
            }
        }

        private static void AssertRefused(IMapper mapper, string[] named)
        {
            foreach (var name in named)
            {
                foreach (var (door, map) in Doors(name))
                {
                    var refused = Assert.Throws<InvalidOperationException>(() => map(mapper));

                    Assert.True(refused.Message.Contains("CreateMap<FncMember, FncCard>"), door);
                    Assert.Contains("CreateMap<IFncMember, FncCard>", refused.Message);
                    Assert.Contains("FncOwner", refused.Message);
                }
            }
        }

        /// <summary>
        /// The pair for the nearest base class applies. The first registered pair that fit used
        /// to, so a pair for Person registered before the pair for Member took an owner past the
        /// Ignore on the Member pair.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePairForTheNearestBaseClassAppliesInEitherOrder(bool reversed)
        {
            var mapper = Registered(reversed, PersonPair, MemberPairIgnoring);

            AssertEvery(mapper, EveryName, "Member", null);
        }

        /// <summary>
        /// An interface is as near as the class that brought it in, so the pair for it comes
        /// before the pair for a base class further up.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APairForAnInterfaceComesBeforeAPairForABaseClassFurtherUp(bool reversed)
        {
            var mapper = Registered(reversed, PersonPair, InterfacePairIgnoring);

            AssertEvery(mapper, EveryName, "IMember", null);
        }

        /// <summary>
        /// A pair for a class and a pair for an interface that class brings in are equally near.
        /// The type the caller named picks one, and with no such type the map is refused.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AClassPairAndAnInterfacePairAtOneLevelGoByTheTypeTheCallerNamed(bool reversed)
        {
            var ignoringOnTheClass = Registered(reversed, InterfacePair, MemberPairIgnoring);
            var ignoringOnTheInterface = Registered(reversed, MemberPair, InterfacePairIgnoring);

            AssertEvery(ignoringOnTheClass, new[] { "member" }, "Member", null);
            AssertEvery(ignoringOnTheClass, new[] { "interface" }, "IMember", "hunter2");
            AssertRefused(ignoringOnTheClass, new[] { "none", "person" });

            AssertEvery(ignoringOnTheInterface, new[] { "interface" }, "IMember", null);
            AssertEvery(ignoringOnTheInterface, new[] { "member" }, "Member", "hunter2");
            AssertRefused(ignoringOnTheInterface, new[] { "none", "person" });
        }

        /// <summary>The pair for the instance's own type comes before everything, an interface it implements included.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePairForTheInstancesOwnTypeComesFirst(bool reversed)
        {
            var mapper = Registered(reversed, InterfacePair, PersonPair, MemberPairIgnoring);
            FncMember Member() => new() { Name = "ann", Password = "hunter2" };

            Assert.Equal("Member", mapper.Map<FncCard>(Member())!.Pair);
            Assert.Null(mapper.Map<FncPerson, FncCard>(Member())!.Password);
            Assert.Null(mapper.Map<IFncMember, FncCard>(Member())!.Password);
            Assert.Null(mapper.Map<IFncMember, FncCard>(Member(), new FncCard()).Password);

            // Its own type still comes first when the pair's destination is a base of the object
            // being filled.
            var gold = mapper.Map<IFncMember, FncCard>(Member(), new FncGoldCard());
            Assert.Equal("Member", gold.Pair);
            Assert.Null(gold.Password);
        }

        /// <summary>
        /// A pair for the type asked for comes before one reached through Include on a pair
        /// further up, and Include still wins over the pair it was declared on.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APairForTheTypeAskedForComesBeforeAnIncludedOne(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<FncPerson, FncCard>().Include<FncMember, FncGoldCard>().AfterMap((s, d) => d.Pair = "Person"),
                c => c.CreateMap<FncMember, FncGoldCard>().AfterMap((s, d) => d.Pair = "Included"),
                MemberPairIgnoring);

            foreach (var name in EveryName)
            {
                foreach (var (door, map) in Doors(name))
                {
                    var card = map(mapper);

                    Assert.True(typeof(FncCard) == card.GetType(), door);
                    Assert.True(card.Pair == "Member", door);
                    Assert.Null(card.Password);
                }
            }

            // Asked for by name, the included pair's destination is a type like any other.
            Assert.Equal("Included", mapper.Map<FncGoldCard>(Owner())!.Pair);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnIncludedPairComesBeforeThePairItWasDeclaredOn(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<FncPerson, FncCard>().Include<FncMember, FncGoldCard>().AfterMap((s, d) => d.Pair = "Person"),
                c => c.CreateMap<FncMember, FncGoldCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "Included"));

            foreach (var built in new[]
            {
                mapper.Map<FncCard>(Owner())!,
                mapper.Map<FncPerson, FncCard>(Owner())!,
                mapper.Map<FncMember, FncCard>(Owner())!,
                mapper.Map<FncSlot<FncCard>>(new FncSlot<FncPerson> { Held = Owner() })!.Held!,
                mapper.Map<FncMember, FncCard>(Owner(), new FncGoldCard()),
                mapper.Map<FncPerson, FncCard>(Owner(), new FncGoldCard()),
            })
            {
                Assert.IsType<FncGoldCard>(built);
                Assert.Equal("Included", built.Pair);
                Assert.Equal("ann", built.Name);
                Assert.Null(built.Password);
            }

            // A plain card is not what the included pair builds, so the pair it was declared on
            // fills it, from the members a person has.
            var plain = mapper.Map<FncMember, FncCard>(Owner(), new FncCard());
            Assert.Equal("Person", plain.Pair);
            Assert.Equal("ann", plain.Name);
            Assert.Null(plain.Password);

            // Nor is a card of another kind, asked for by name.
            var silver = mapper.Map<FncSilverCard>(Owner())!;
            Assert.IsType<FncSilverCard>(silver);
            Assert.Equal("Person", silver.Pair);
        }

        public interface IFncNamed
        {
            string? Name { get; }
        }

        public interface IFncSecretive : IFncNamed
        {
            new string? Name { get; }

            string? Password { get; }
        }

        public class FncAgent : IFncSecretive
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
        }

        /// <summary>Of two interfaces at one level, the one that extends the other is the nearer.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfTwoInterfacePairsTheMoreDerivedInterfaceApplies(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<IFncNamed, FncCard>().AfterMap((s, d) => d.Pair = "Named"),
                c => c.CreateMap<IFncSecretive, FncCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "Secretive"));
            FncAgent Agent() => new() { Name = "ann", Password = "hunter2" };

            foreach (var card in new[]
            {
                mapper.Map<FncCard>(Agent())!,
                mapper.Map<IFncNamed, FncCard>(Agent())!,
                mapper.Map<IFncNamed, FncCard>(Agent(), new FncCard()),
                mapper.Map<FncSlot<FncCard>>(new FncSlot<IFncNamed> { Held = Agent() })!.Held!,
            })
            {
                Assert.Equal("Secretive", card.Pair);
                Assert.Equal("ann", card.Name);
                Assert.Null(card.Password);
            }
        }

        /// <summary>
        /// Of two pairs from one source type, the one whose destination is nearest the object
        /// being filled applies.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OfTwoPairsFromOneSourceTheNearestDestinationApplies(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<FncMember, FncCard>().AfterMap((s, d) => d.Pair = "Card"),
                c => c.CreateMap<FncMember, FncGoldCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "Gold"));

            var gold = mapper.Map<FncMember, FncCard>(Owner(), new FncGoldCard());
            var plain = mapper.Map<FncMember, FncCard>(Owner(), new FncCard());
            var built = mapper.Map<FncCard>(Owner())!;

            Assert.Equal("Gold", gold.Pair);
            Assert.Null(gold.Password);
            Assert.Equal("Card", plain.Pair);
            Assert.Equal("Card", built.Pair);
            Assert.IsType<FncCard>(built);
        }

        public interface IFncStop
        {
            string? Name { get; }
            IFncStop? Next { get; }
        }

        public class FncPlace
        {
            public string? Name { get; set; }
            public FncPlace? Next { get; set; }
        }

        public class FncStation : FncPlace, IFncStop
        {
            IFncStop? IFncStop.Next => Next as IFncStop;
        }

        /// <summary>
        /// A pair from an interface onto a class that does not implement it still maps an
        /// instance onto its own kind when the instance is both, so a cycle through it stops at
        /// the copy already made.
        /// </summary>
        [Fact]
        public void ACycleThroughAPairFromAnInterfaceOntoAnUnrelatedClassStopsAtTheCopy()
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<IFncStop, FncPlace>()).CreateMapper();
            var station = new FncStation { Name = "a" };
            station.Next = station;

            var copy = mapper.Map<FncPlace>(station)!;

            Assert.NotSame(station, copy);
            Assert.Equal("a", copy.Name);
            Assert.Same(copy, copy.Next);
        }

        // A pair for a base class or an interface reads that type's members.

        public class FncFolder
        {
            public string Title { get; set; } = "";
            public FncUser? Owner { get; set; }
        }

        public class FncSealedFolder : FncFolder
        {
            public string? Code { get; set; }
        }

        public class FncFolderView
        {
            public string Title { get; set; } = "";
            public FncUserView? Owner { get; set; }
            public string? Code { get; set; }
        }

        public record FncFolderRecord(string Title, FncUserView? Owner, string? Code);

        [Fact]
        public void APairForABaseClassStillAppliesTheNestedPairsUnderItsMembers()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncFolder, FncFolderView>();
                c.CreateMap<FncFolder, FncFolderRecord>();
            }).CreateMapper();
            FncSealedFolder Folder() => new() { Title = "tax", Code = "0000", Owner = Ann() };

            var views = new[]
            {
                mapper.Map<FncFolderView>(Folder())!,
                mapper.Map<FncFolder, FncFolderView>(Folder())!,
                mapper.Map<FncFolder, FncFolderView>(Folder(), new FncFolderView()),
                mapper.Map<List<FncFolderView>>(new List<FncFolder> { Folder() })![0],
            };
            var record = mapper.Map<FncFolderRecord>(Folder())!;

            Assert.All(views, view =>
            {
                Assert.Equal("tax", view.Title);
                Assert.Null(view.Code);
                Assert.Equal("ann", view.Owner!.Name);
                Assert.Null(view.Owner.Password);
            });
            Assert.Equal("tax", record.Title);
            Assert.Null(record.Code);
            Assert.Equal("ann", record.Owner!.Name);
            Assert.Null(record.Owner.Password);
        }

        public interface IFncAccount
        {
            string? Name { get; }
            string? Password { get; }
        }

        public class FncHiddenAccount : IFncAccount
        {
            string? IFncAccount.Name => "ann";

            string? IFncAccount.Password => "hunter2";
        }

        /// <summary>
        /// A pair on an interface reads through the interface, so a member the instance
        /// implements explicitly is read. Planning for the instance's type found no public Name.
        /// </summary>
        [Fact]
        public void APairOnAnInterfaceReadsMembersTheInstanceImplementsExplicitly()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<IFncAccount, FncCard>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();

            foreach (var card in new[]
            {
                mapper.Map<FncCard>(new FncHiddenAccount())!,
                mapper.Map<IFncAccount, FncCard>(new FncHiddenAccount())!,
                mapper.Map<IFncAccount, FncCard>(new FncHiddenAccount(), new FncCard()),
                mapper.Map<FncSlot<FncCard>>(new FncSlot<IFncAccount> { Held = new FncHiddenAccount() })!.Held!,
            })
            {
                Assert.Equal("ann", card.Name);
                Assert.Null(card.Password);
            }
        }

        public struct FncCoin
        {
            public string? Name { get; set; }
            public string? Password { get; set; }
        }

        /// <summary>
        /// A nullable struct named as the source holds the struct, and the struct's pair applies.
        /// It was taken for a value type with nothing inside to ask, and went to the core mapper.
        /// </summary>
        [Fact]
        public void ANullableStructNamedAsTheSourceUsesThePairForTheStruct()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncCoin, FncUserView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            FncCoin? coin = new FncCoin { Name = "ann", Password = "hunter2" };
            FncCoin? none = null;

            var built = mapper.Map<FncCoin?, FncUserView>(coin)!;
            var filled = mapper.Map<FncCoin?, FncUserView>(coin, new FncUserView());

            Assert.Equal("ann", built.Name);
            Assert.Null(built.Password);
            Assert.Equal("ann", filled.Name);
            Assert.Null(filled.Password);
            Assert.Null(mapper.Map<FncCoin?, FncUserView>(none));
        }

        // A struct pair that holds a configured pair.

        public class FncCase
        {
            public string Label { get; set; } = "";
            public FncUser? Owner { get; set; }
        }

        public struct FncCaseStruct
        {
            public string? Label { get; set; }
            public FncUserView? Owner { get; set; }
        }

        public class FncShelf
        {
            public FncCase? Case { get; set; }
            public List<FncCase> Cases { get; set; } = new();
        }

        public class FncShelfView
        {
            public FncCaseStruct Case { get; set; }
            public List<FncCaseStruct> Cases { get; set; } = new();
        }

        [Fact]
        public void AStructPairAppliesTheNestedPairItHolds()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncCase, FncCaseStruct>();
            }).CreateMapper();
            FncCase Case() => new() { Label = "red", Owner = Ann() };
            var shelf = new FncShelf { Case = Case(), Cases = { Case() } };

            var top = mapper.Map<FncCaseStruct>(Case());
            var typed = mapper.Map<FncCase, FncCaseStruct>(Case());
            var view = mapper.Map<FncShelfView>(shelf)!;
            var onto = mapper.Map(shelf, new FncShelfView());

            Assert.All(new[] { top, typed, view.Case, view.Cases[0], onto.Case, onto.Cases[0] }, held =>
            {
                Assert.Equal("red", held.Label);
                Assert.Equal("ann", held.Owner!.Name);
                Assert.Null(held.Owner.Password);
            });
        }

        public struct FncSeal
        {
            public string? Text { get; set; }
        }

        public class FncWax
        {
            public string? Text { get; set; }
        }

        public class FncLetter
        {
            public FncWax? Seal { get; set; }
            public string? Mark { get; set; }
        }

        public class FncLetterView
        {
            public FncSeal Seal { get; set; }
            public FncSeal Mark { get; set; }
        }

        /// <summary>
        /// A struct member no pair applies to is not touched, so a destination that already
        /// exists keeps the value it has, and a converter from a string still runs once.
        /// </summary>
        [Fact]
        public void AStructMemberNoPairAppliesToKeepsItsValue()
        {
            var converted = 0;
            var withConverter = new MapperConfiguration(c =>
            {
                c.CreateMap<FncLetter, FncLetterView>();
                c.CreateConverter<string, FncSeal>(s =>
                {
                    converted++;
                    return new FncSeal { Text = "mark:" + s };
                });
            }).CreateMapper();
            var withPair = new MapperConfiguration(c =>
            {
                c.CreateMap<FncLetter, FncLetterView>();
                c.CreateMap<FncWax, FncSeal>().ForMember(d => d.Text, o => o.MapFrom(s => "wax:" + s.Text));
            }).CreateMapper();
            FncLetterView Sealed() => new() { Seal = new FncSeal { Text = "kept" }, Mark = new FncSeal { Text = "kept" } };

            var noPair = withConverter.Map(new FncLetter { Seal = new FncWax { Text = "red" }, Mark = "x" }, Sealed());
            var nothingToMap = withPair.Map(new FncLetter(), Sealed());
            var mapped = withPair.Map(new FncLetter { Seal = new FncWax { Text = "red" } }, Sealed());

            Assert.Equal("kept", noPair.Seal.Text);
            Assert.Equal("mark:x", noPair.Mark.Text);
            Assert.Equal(1, converted);
            Assert.Equal("kept", nothingToMap.Seal.Text);
            Assert.Equal("wax:red", mapped.Seal.Text);
            Assert.Equal("kept", mapped.Mark.Text);
        }

        // What the copies of one call are kept by.

        public class FncLeafBase
        {
            public string? Name { get; set; }
        }

        public class FncLeaf : FncLeafBase
        {
            public string? Secret { get; set; }
        }

        public class FncTwig
        {
            public FncLeaf? First { get; set; }
            public FncLeaf? Second { get; set; }
        }

        public class FncTwigCopy
        {
            public FncLeaf? First { get; set; }
            public FncLeafBase? Second { get; set; }
        }

        [Fact]
        public void OneInstanceMappedToTwoTypesInOneCallGetsACopyOfEach()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncLeaf, FncLeaf>().ForMember(d => d.Secret, o => o.Ignore());
                c.CreateMap<FncLeaf, FncLeafBase>();
                c.CreateMap<FncTwig, FncTwigCopy>();
            }).CreateMapper();
            var leaf = new FncLeaf { Name = "oak", Secret = "s" };

            var copy = mapper.Map<FncTwigCopy>(new FncTwig { First = leaf, Second = leaf })!;

            Assert.IsType<FncLeaf>(copy.First);
            Assert.Equal(typeof(FncLeafBase), copy.Second!.GetType());
            Assert.Equal("oak", copy.Second.Name);
            Assert.NotSame(leaf, copy.First);
        }

        [Fact]
        public void AMapperCalledFromAHookOfAnotherMakesItsOwnCopy()
        {
            var inner = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>().ForMember(d => d.Name, o => o.MapFrom(s => "inner " + s.Name))).CreateMapper();
            FncNode? fromInner = null;
            var outer = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .ForMember(d => d.Secret, o => o.Ignore())
                    .AfterMap((s, d) => fromInner = inner.Map<FncNode>(s))).CreateMapper();
            var node = new FncNode { Name = "root", Secret = "s" };

            var copy = outer.Map<FncNode>(node)!;

            Assert.Equal("root", copy.Name);
            Assert.Null(copy.Secret);
            Assert.NotSame(copy, fromInner);
            Assert.Equal("inner root", fromInner!.Name);
            Assert.Equal("s", fromInner.Secret);
        }

        public class FncRoot
        {
            public string? Name { get; set; }
        }

        public class FncMid : FncRoot
        {
        }

        public class FncTip : FncMid
        {
        }

        public class FncSide : FncRoot
        {
        }

        public class FncTwo<T>
        {
            public T? First { get; set; }
            public T? Second { get; set; }
        }

        /// <summary>
        /// Whether an instance is copied once per call goes by the instance, not by the pair it is
        /// mapped through: a tip is a mid already, a side is not.
        /// </summary>
        [Fact]
        public void TheCopyRuleFollowsTheInstanceNotThePairItIsMappedThrough()
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<FncRoot, FncMid>()).CreateMapper();
            var tip = new FncTip { Name = "tip" };
            var side = new FncSide { Name = "side" };

            var tips = mapper.Map<FncTwo<FncMid>>(new FncTwo<FncRoot> { First = tip, Second = tip })!;
            var sides = mapper.Map<FncTwo<FncMid>>(new FncTwo<FncRoot> { First = side, Second = side })!;
            var tipsAgain = mapper.Map<FncTwo<FncMid>>(new FncTwo<FncRoot> { First = tip, Second = tip })!;

            Assert.NotSame(tip, tips.First);
            Assert.Same(tips.First, tips.Second);
            Assert.NotSame(sides.First, sides.Second);
            Assert.Same(tipsAgain.First, tipsAgain.Second);
        }

        public class FncBranch : FncNode
        {
        }

        [Fact]
        public void BackReferencesPointAtTheDestinationHandedInWhenEitherSideIsADerivedType()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>().ForMember(d => d.Secret, o => o.Ignore())).CreateMapper();
            var derivedSource = new FncBranch { Name = "root" };
            derivedSource.Children.Add(new FncNode { Name = "child", Secret = "s", Parent = derivedSource });

            var ontoPlain = mapper.Map<FncNode, FncNode>(derivedSource, new FncNode());
            var ontoDerived = mapper.Map<FncNode, FncNode>(Tree(2), new FncBranch());

            Assert.Same(ontoPlain, Assert.Single(ontoPlain.Children).Parent);
            Assert.Null(ontoPlain.Children[0].Secret);
            Assert.Equal(2, ontoDerived.Children.Count);
            Assert.All(ontoDerived.Children, child => Assert.Same(ontoDerived, child.Parent));
        }

        /// <summary>
        /// Mapping a source onto an existing destination from inside a hook makes that destination
        /// the copy of the source for the rest of the call.
        /// </summary>
        [Fact]
        public void AMapOntoAnExistingDestinationInsideAHookBecomesTheCopyOfItsSource()
        {
            IMapper mapper = null!;
            var other = new FncNode();
            var entered = false;
            mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>().BeforeMap((s, d) =>
                {
                    if (s.Name != "root" || entered) return;
                    entered = true;

                    mapper.Map(s, other);
                })).CreateMapper();

            var copy = mapper.Map<FncNode, FncNode>(Tree(2))!;

            Assert.Equal(2, other.Children.Count);
            Assert.All(other.Children, child => Assert.Same(other, child.Parent));
            Assert.Same(other.Children[0], copy.Children[0]);
        }

        /// <summary>
        /// When that map fails and the hook catches it, the copy the outer call had made of the
        /// source is the copy again.
        /// </summary>
        [Fact]
        public void AFailedMapOntoAnExistingDestinationPutsBackTheCopyItReplaced()
        {
            IMapper mapper = null!;
            var failing = true;
            var tried = false;
            mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .BeforeMap((s, d) =>
                    {
                        if (s.Name != "child 0" || tried) return;
                        tried = true;

                        try
                        {
                            mapper.Map(s.Parent!, new FncNode());
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    })
                    .AfterMap((s, d) =>
                    {
                        if (failing && s.Name == "child 1")
                        {
                            failing = false;
                            throw new InvalidOperationException("stop");
                        }
                    })).CreateMapper();

            var copy = mapper.Map<FncNode, FncNode>(Tree(2))!;

            Assert.True(tried);
            Assert.False(failing);
            Assert.Equal(2, copy.Children.Count);
            Assert.All(copy.Children, child => Assert.Same(copy, child.Parent));
        }

        /// <summary>
        /// A map that fails after a finished map onto an existing destination took over as the
        /// copy of its source leaves that destination as the copy, whether the failed copy was
        /// the first of the call or a later one.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFailedMapLeavesTheFinishedCopyThatTookItsPlace(bool firstOfTheCall)
        {
            IMapper mapper = null!;
            var other = new FncNode();
            var step = 0;

            void Try(FncNode node)
            {
                if (step != 0) return;
                step = 1;

                try
                {
                    mapper.Map<FncNode, FncNode>(node);
                }
                catch (InvalidOperationException)
                {
                }
            }

            mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncGrove, FncGroveView>().BeforeMap((s, d) => Try(s.Root!.Children[1]));
                c.CreateMap<FncNode, FncNode>().BeforeMap((s, d) =>
                {
                    if (s.Name == "root")
                    {
                        Try(s.Children[1]);
                    }
                    else if (s.Name == "child 1" && step == 1)
                    {
                        step = 2;
                        mapper.Map(s, other);
                        throw new InvalidOperationException("stop");
                    }
                });
            }).CreateMapper();

            var copy = firstOfTheCall
                ? mapper.Map<FncGroveView>(new FncGrove { Root = Tree(2) })!.Root!
                : mapper.Map<FncNode, FncNode>(Tree(2))!;

            Assert.Equal(2, step);
            Assert.Same(other, copy.Children[1]);
            Assert.Same(copy, other.Parent);
            Assert.Same(copy, copy.Children[0].Parent);
        }

        public record FncToken
        {
            public string? Value { get; set; }
        }

        public class FncRing
        {
            public List<FncToken> Tokens { get; set; } = new();
        }

        /// <summary>Two records that are equal are still two instances, and each gets its copy.</summary>
        [Fact]
        public void TwoEqualRecordsInOneListAreCopiedSeparately()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncToken, FncToken>();
                c.CreateMap<FncRing, FncRing>();
            }).CreateMapper();
            var ring = new FncRing { Tokens = { new FncToken { Value = "a" }, new FncToken { Value = "a" } } };

            var copy = mapper.Map<FncRing>(ring)!;
            var top = mapper.Map<List<FncToken>>(ring.Tokens)!;

            Assert.NotSame(top[0], top[1]);
            Assert.Equal(2, copy.Tokens.Count);
            Assert.NotSame(copy.Tokens[0], copy.Tokens[1]);
            Assert.NotSame(ring.Tokens[0], copy.Tokens[0]);
            Assert.NotSame(ring.Tokens[1], copy.Tokens[1]);
        }

        // Two pairs reached through Include that fit an instance equally.

        public interface IFncGuest
        {
            string? Name { get; }
        }

        public interface IFncPatron : IFncGuest
        {
            string? Password { get; }
        }

        public class FncVisitor : IFncGuest
        {
            public string? Name { get; set; }
        }

        public class FncRegular : FncVisitor, IFncPatron
        {
            public string? Password { get; set; }
        }

        public class FncVip : FncRegular
        {
        }

        /// <summary>
        /// The type the caller named picks between two included pairs, as it does between two
        /// pairs registered for the destination type. The included pair was chosen by that name
        /// and then chosen again without it, so the call threw on the tie it had just settled.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoIncludedPairsAtOneLevelGoByTheTypeTheCallerNamed(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<FncVisitor, FncCard>().Include<FncRegular, FncGoldCard>(),
                c => c.CreateMap<FncRegular, FncGoldCard>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Pair = "Regular"),
                c => c.CreateMap<IFncGuest, FncCard>().Include<IFncPatron, FncGoldCard>(),
                c => c.CreateMap<IFncPatron, FncGoldCard>().AfterMap((s, d) => d.Pair = "Patron"));
            FncVip Vip() => new() { Name = "ann", Password = "hunter2" };

            foreach (var card in new[]
            {
                mapper.Map<FncRegular, FncCard>(Vip())!,
                mapper.Map<FncSlot<FncCard>>(new FncSlot<FncRegular> { Held = Vip() })!.Held!,
                mapper.Map<List<FncCard>>(new List<FncRegular> { Vip() })![0],
            })
            {
                Assert.IsType<FncGoldCard>(card);
                Assert.Equal("Regular", card.Pair);
                Assert.Null(card.Password);
            }

            foreach (var card in new[]
            {
                mapper.Map<IFncPatron, FncCard>(Vip())!,
                mapper.Map<FncSlot<FncCard>>(new FncSlot<IFncPatron> { Held = Vip() })!.Held!,
            })
            {
                Assert.IsType<FncGoldCard>(card);
                Assert.Equal("Patron", card.Pair);
                Assert.Equal("hunter2", card.Password);
            }

            // With no type named there is still nothing to choose by.
            var refused = Assert.Throws<InvalidOperationException>(() => mapper.Map<FncCard>(Vip()));
            Assert.Contains("CreateMap<FncRegular, FncGoldCard>", refused.Message);
            Assert.Contains("CreateMap<IFncPatron, FncGoldCard>", refused.Message);
        }

        // A converter for the type a member declares, and a pair for the type it holds.

        public class FncClerk : FncUser
        {
        }

        /// <summary>
        /// The instance decides, as it does everywhere else. The converter registered for the
        /// declared type was applied to whatever the member held, so an admin in a member
        /// declared as a user went past the Ignore on the admin pair.
        /// </summary>
        [Fact]
        public void AMemberDeclaredAsATypeWithAConverterGoesThroughThePairForTheInstanceItHolds()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateConverter<FncUser, FncUserView>(s => new FncUserView { Name = s.Name, Password = s.Password, Display = "converter" });
                c.CreateMap<FncAdmin, FncUserView>()
                    .ForMember(d => d.Password, o => o.Ignore())
                    .ForMember(d => d.Display, o => o.ResolveUsing(s => "pair"));
            }).CreateMapper();
            FncUser Admin() => new FncAdmin { Name = "root", Password = "hunter2", Level = 9 };

            foreach (var view in new[]
            {
                mapper.Map<FncUser, FncUserView>(Admin())!,
                mapper.Map<List<FncUserView>>(new List<FncUser> { Admin() })![0],
                mapper.Map<FncSlot<FncUserView>>(new FncSlot<FncUser> { Held = Admin() })!.Held!,
                mapper.Map(new FncSlot<FncUser> { Held = Admin() }, new FncSlot<FncUserView>()).Held!,
            })
            {
                Assert.Equal("pair", view.Display);
                Assert.Equal("root", view.Name);
                Assert.Null(view.Password);
            }

            // The converter still applies to the declared type itself, and to a type below it
            // that the configuration says nothing about.
            foreach (var held in new FncUser[] { Ann(), new FncClerk { Name = "ann", Password = "hunter2" } })
            {
                var view = mapper.Map<FncSlot<FncUserView>>(new FncSlot<FncUser> { Held = held })!.Held!;

                Assert.Equal("converter", view.Display);
                Assert.Equal("hunter2", view.Password);
            }
        }

        // A member with a converter that leads back to a pair built by a factory.

        public class FncBead
        {
            public string Name { get; set; } = "";
            public FncBead? Next { get; set; }
        }

        public class FncGlassBead : FncBead
        {
        }

        public class FncClearBead : FncGlassBead
        {
        }

        public class FncBeadView
        {
            public string Name { get; set; } = "";
            public FncBeadView? Next { get; set; }
        }

        public class FncClearBeadView : FncBeadView
        {
        }

        /// <summary>The most a factory is called before the test gives up on the map ending.</summary>
        private const int BeadLimit = 300;

        /// <summary>
        /// A converter for beads and a pair for glass beads built by a factory, directly or
        /// through an <c>Include</c>. The factory throws past <see cref="BeadLimit"/> calls, so
        /// a map that does not end fails the test and leaves the test host running.
        /// </summary>
        private static IMapper BeadMapper(bool included, Action built) => new MapperConfiguration(c =>
        {
            c.CreateConverter<FncBead, FncBeadView>(s => new FncBeadView { Name = "converter " + s.Name });

            if (included)
            {
                c.CreateMap<FncGlassBead, FncBeadView>().Include<FncClearBead, FncClearBeadView>();
                c.CreateMap<FncClearBead, FncClearBeadView>().ConstructUsing(s =>
                {
                    built();
                    return new FncClearBeadView { Name = s.Name };
                });
            }
            else
            {
                c.CreateMap<FncGlassBead, FncBeadView>().ConstructUsing(s =>
                {
                    built();
                    return new FncBeadView { Name = s.Name };
                });
            }
        }).CreateMapper();

        private static int Length(FncBeadView? view)
        {
            var length = 0;
            for (; view != null && length <= BeadLimit; view = view.Next) length++;

            return length;
        }

        /// <summary>
        /// A pair with a <c>ConstructUsing</c> counted no level of depth. Once a member with a
        /// converter for its declared type went through the pair for the instance it holds, a
        /// bead whose next bead was itself was mapped until the stack was gone, which no caller
        /// can catch.
        /// </summary>
        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(true, false, true)]
        public void AMemberConverterThatLeadsBackToAPairBuiltByAFactoryStopsAtTheDepthLimit(bool included, bool ring, bool inPlace)
        {
            var built = 0;
            var mapper = BeadMapper(included, () =>
            {
                if (++built > BeadLimit) throw new InvalidOperationException("The map did not stop.");
            });
            FncBead first = included ? new FncClearBead { Name = "first" } : new FncGlassBead { Name = "first" };
            FncBead second = included ? new FncClearBead { Name = "second" } : new FncGlassBead { Name = "second" };
            first.Next = ring ? second : first;
            second.Next = first;

            var view = inPlace
                ? mapper.Map(new FncSlot<FncBead> { Held = first }, new FncSlot<FncBeadView>()).Held
                : mapper.Map<FncSlot<FncBeadView>>(new FncSlot<FncBead> { Held = first })!.Held;

            // More than one, so the member did go through the pair, and an end to it.
            Assert.InRange(built, 2, BeadLimit);
            Assert.Equal(built, Length(view));
            Assert.Equal("first", view!.Name);
            Assert.Equal(ring ? "second" : "first", view.Next!.Name);
        }

        /// <summary>A chain that does not come back on itself is mapped to its end.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AChainThroughAPairBuiltByAFactoryIsMappedToItsEnd(bool included)
        {
            var built = 0;
            var mapper = BeadMapper(included, () => built++);
            FncBead first = included ? new FncClearBead { Name = "0" } : new FncGlassBead { Name = "0" };
            var last = first;
            for (var i = 1; i < 200; i++)
            {
                last.Next = included ? new FncClearBead { Name = i.ToString() } : new FncGlassBead { Name = i.ToString() };
                last = last.Next;
            }

            // On a thread of its own with room to spare. The stack guard ends a chain early when the
            // thread is low on stack, and how much the runner's thread has left is not the test's to
            // know: on a thread of 384 KB this chain stopped at 159.
            FncBeadView view = null!;
            OnANewThread(() => view = mapper.Map<FncBead, FncBeadView>(first)!, 16 * 1024 * 1024);

            Assert.Equal(200, built);
            Assert.Equal(200, Length(view));
            for (var i = 0; i < 199; i++) view = view.Next!;
            Assert.Equal("199", view.Name);
        }

        public class FncYard
        {
            public string City { get; set; } = "";
        }

        public class FncYardView
        {
            public string City { get; set; } = "";
        }

        public class FncPorter
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
            public FncYard? Yard { get; set; }
        }

        public class FncHeadPorter : FncPorter
        {
        }

        public record FncPorterCard(string Name, string? Password, FncYardView? Yard);

        public struct FncPorterTag
        {
            public string Name { get; set; }
            public string? Password { get; set; }
            public FncYardView? Yard { get; set; }
        }

        public class FncWagon
        {
            public FncWagon? Next { get; set; }
            public FncPorter? Porter { get; set; }
        }

        public class FncWagonView<T>
        {
            public FncWagonView<T>? Next { get; set; }
            public T? Porter { get; set; }
        }

        private static FncWagon Train(int wagons)
        {
            var first = new FncWagon();
            var last = first;
            for (var i = 0; i < wagons; i++)
            {
                last.Porter = new FncHeadPorter { Name = "porter " + i, Password = "hunter2", Yard = new FncYard { City = "city " + i } };
                if (i == wagons - 1) break;

                last.Next = new FncWagon();
                last = last.Next;
            }

            return first;
        }

        /// <summary>
        /// A pair with no factory whose destination the core builds is left to the core's own
        /// count. Sixty wagons deep is past the depth ceiling, where an instance counted twice
        /// is taken for a cycle and its record or struct comes back empty.
        /// </summary>
        [Fact]
        public void AMemberWithAConverterStillMapsARecordOrAStructPastTheDepthCeiling()
        {
            var cards = new MapperConfiguration(c =>
            {
                c.CreateConverter<FncPorter, FncPorterCard>(s => new FncPorterCard("converter", s.Password, null));
                c.CreateMap<FncHeadPorter, FncPorterCard>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncWagon, FncWagonView<FncPorterCard>>();
            }).CreateMapper();
            var tags = new MapperConfiguration(c =>
            {
                c.CreateConverter<FncPorter, FncPorterTag>(s => new FncPorterTag { Name = "converter", Password = s.Password });
                c.CreateMap<FncHeadPorter, FncPorterTag>().ForMember(d => d.Password, o => o.Ignore());
                c.CreateMap<FncWagon, FncWagonView<FncPorterTag>>();
            }).CreateMapper();

            var card = cards.Map<FncWagonView<FncPorterCard>>(Train(60));
            var tag = tags.Map<FncWagonView<FncPorterTag>>(Train(60));

            for (var i = 0; i < 60; i++, card = card.Next, tag = tag.Next)
            {
                Assert.Equal("porter " + i, card!.Porter!.Name);
                Assert.Equal("city " + i, card.Porter.Yard!.City);
                Assert.Null(card.Porter.Password);
                Assert.Equal("porter " + i, tag!.Porter.Name);
                Assert.Equal("city " + i, tag.Porter.Yard!.City);
                Assert.Null(tag.Porter.Password);
            }

            Assert.Null(card);
            Assert.Null(tag);
        }

        // A copy that is put back keeps its place among the copies of the call.

        /// <summary>
        /// A failed map onto an existing destination puts back the copy it replaced. Put back as
        /// the newest copy of the call, the root was removed again when the child that was being
        /// mapped at the time failed, and the child mapped after that got a second copy of the
        /// root for its parent.
        /// </summary>
        [Fact]
        public void ACopyPutBackAfterAFailedMapKeepsItsPlaceWhenAnOlderMapFails()
        {
            IMapper mapper = null!;
            FncNode? root = null;
            var triedOnto = false;
            var childFailed = false;

            mapper = new MapperConfiguration(c =>
                c.CreateMap<FncNode, FncNode>()
                    .ForMember(d => d.Children, o => o.Ignore())
                    .BeforeMap((s, d) =>
                    {
                        if (s.Name == "root" && d.Name == "other") throw new InvalidOperationException("onto fails");
                        if (s.Name != "child 0" || childFailed) return;

                        if (!triedOnto)
                        {
                            triedOnto = true;

                            try
                            {
                                mapper.Map(root!, new FncNode { Name = "other" });
                            }
                            catch (InvalidOperationException)
                            {
                            }
                        }

                        childFailed = true;
                        throw new InvalidOperationException("child fails once");
                    })
                    .AfterMap((s, d) =>
                    {
                        if (s.Name != "root") return;

                        d.Children = new List<FncNode>();
                        foreach (var child in s.Children)
                        {
                            FncNode? copy;
                            try
                            {
                                copy = mapper.Map<FncNode>(child);
                            }
                            catch (InvalidOperationException)
                            {
                                copy = mapper.Map<FncNode>(child);
                            }

                            d.Children.Add(copy!);
                        }
                    })).CreateMapper();

            root = Tree(1);
            var mapped = mapper.Map<FncNode>(root)!;

            Assert.True(triedOnto);
            Assert.True(childFailed);
            Assert.Same(mapped, Assert.Single(mapped.Children).Parent);
        }

        // One instance under two declarations, each of which picks another pair.

        public class FncSeats
        {
            public IFncMember? AsInterface { get; set; }
            public FncMember? AsMember { get; set; }
            public FncMember? AsMemberAgain { get; set; }
        }

        public class FncSeatCopies
        {
            public FncMember? AsInterface { get; set; }
            public FncMember? AsMember { get; set; }
            public FncMember? AsMemberAgain { get; set; }
        }

        /// <summary>
        /// A copy is handed out again only for the pair that made it. The copies of a call were
        /// kept by source and destination type alone, so the member declared as the class
        /// received the copy the interface pair had made, with the password its own pair ignores.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OneInstanceUnderTwoDeclarationsIsCopiedByThePairEachDeclarationPicks(bool reversed)
        {
            var mapper = Registered(
                reversed,
                c => c.CreateMap<FncMember, FncMember>().ForMember(d => d.Password, o => o.Ignore()).AfterMap((s, d) => d.Name = "by Member"),
                c => c.CreateMap<IFncMember, FncMember>().AfterMap((s, d) => d.Name = "by IMember"));
            var owner = Owner();

            var copies = mapper.Map<FncSeatCopies>(new FncSeats { AsInterface = owner, AsMember = owner, AsMemberAgain = owner })!;

            Assert.Equal("by Member", copies.AsMember!.Name);
            Assert.Null(copies.AsMember.Password);
            Assert.Equal("by IMember", copies.AsInterface!.Name);
            Assert.Equal("hunter2", copies.AsInterface.Password);
            Assert.NotSame(copies.AsMember, copies.AsInterface);

            // Two members that pick the same pair still share one copy.
            Assert.Same(copies.AsMember, copies.AsMemberAgain);

            // The same holds onto an existing destination.
            var filled = mapper.Map(new FncSeats { AsInterface = owner, AsMember = owner, AsMemberAgain = owner }, new FncSeatCopies());

            Assert.Null(filled.AsMember!.Password);
            Assert.Equal("hunter2", filled.AsInterface!.Password);
            Assert.Same(filled.AsMember, filled.AsMemberAgain);
        }

        // A destination handed in, and a pair that ties only when a destination is built.

        public interface IFncTagged
        {
        }

        public class FncStem : IFncTagged
        {
            public string Name { get; set; } = "";
            public string? Secret { get; set; }
            public FncStem? Parent { get; set; }
            public List<FncStem> Shoots { get; set; } = new();
        }

        public class FncGraftedStem : FncStem
        {
        }

        public class FncWildStem : FncStem
        {
        }

        /// <summary>
        /// A pair reached through <c>Include</c> is a candidate only when the destination is
        /// built, so the pair for the stem ties there and stands alone onto an existing stem.
        /// The destination handed in was kept by the mapper and looked for by the pair the
        /// named type picked, so a shoot that pointed back at the root got a second copy of
        /// the root for its parent.
        /// </summary>
        [Fact]
        public void ADestinationHandedInIsTheCopyWhereBuildingOneWouldTie()
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FncStem, FncStem>().ForMember(d => d.Secret, o => o.Ignore());
                c.CreateMap<object, FncStem>().Include<IFncTagged, FncGraftedStem>();
                c.CreateMap<IFncTagged, FncGraftedStem>();
            }).CreateMapper();
            var root = new FncWildStem { Name = "root", Secret = "s" };
            root.Parent = root;
            root.Shoots.Add(new FncWildStem { Name = "shoot", Secret = "s", Parent = root });

            var onto = mapper.Map<FncStem, FncStem>(root, new FncStem());
            var built = mapper.Map<FncStem, FncStem>(root)!;

            Assert.Same(onto, onto.Parent);
            Assert.Same(onto, Assert.Single(onto.Shoots).Parent);
            Assert.Null(onto.Secret);
            Assert.Null(onto.Shoots[0].Secret);

            // Building one already kept its copies by the pair.
            Assert.Same(built, built.Parent);
            Assert.Same(built, Assert.Single(built.Shoots).Parent);
            Assert.Null(built.Shoots[0].Secret);
        }

        // A collection held as a collection of a base type.

        /// <summary>
        /// An array of owners fits a member declared as an array of members, and a list of owners
        /// an <c>IEnumerable</c> of members. The collection's own element type then names neither
        /// tied pair, and what the holder declares picks one. Only the collection was asked, so
        /// these threw.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACollectionHeldAsOneOfABaseTypeGoesByWhatItsHolderDeclares(bool reversed)
        {
            var mapper = Registered(reversed, InterfacePair, MemberPairIgnoring);
            FncMember[] array = new FncOwner[] { Owner() };
            IEnumerable<FncMember> list = new List<FncOwner> { Owner() };

            foreach (var card in new[]
            {
                mapper.Map<FncSlot<FncCard[]>>(new FncSlot<FncMember[]> { Held = array })!.Held![0],
                mapper.Map<FncSlot<List<FncCard>>>(new FncSlot<IEnumerable<FncMember>> { Held = list })!.Held![0],
                mapper.Map<FncMember[], FncCard[]>(array)![0],
                mapper.Map<IEnumerable<FncMember>, List<FncCard>>(list)![0],
            })
            {
                Assert.Equal("Member", card.Pair);
                Assert.Equal("ann", card.Name);
                Assert.Null(card.Password);
            }

            var asInterface = mapper.Map<FncSlot<List<FncCard>>>(
                new FncSlot<IEnumerable<IFncMember>> { Held = new List<FncOwner> { Owner() } })!.Held![0];
            Assert.Equal("IMember", asInterface.Pair);
            Assert.Equal("hunter2", asInterface.Password);

            // The collection's own element type still comes first when a pair is registered for it.
            var ownType = mapper.Map<FncSlot<List<FncCard>>>(
                new FncSlot<IEnumerable<IFncMember>> { Held = new List<FncMember> { Owner() } })!.Held![0];
            Assert.Equal("Member", ownType.Pair);

            // With no holder, and an element type that names no pair, there is nothing to go by.
            Assert.Throws<InvalidOperationException>(() => mapper.Map<List<FncCard>>(new List<FncOwner> { Owner() }));
            Assert.Throws<InvalidOperationException>(() => mapper.Map<object, List<FncCard>>(new List<FncOwner> { Owner() }));
        }

        // An array is read by index only when it starts at zero.

        [Fact]
        public void AnArrayThatDoesNotStartAtZeroIsMappedThroughThePair()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncUserView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            var fromOne = Array.CreateInstance(typeof(FncUser), new[] { 2 }, new[] { 1 });
            fromOne.SetValue(Ann(), 1);
            fromOne.SetValue(Ann(), 2);

            var views = mapper.Map<List<FncUserView>>(fromOne)!;

            Assert.Equal(2, views.Count);
            Assert.All(views, view =>
            {
                Assert.Equal("ann", view.Name);
                Assert.Null(view.Password);
            });
        }
    }
}
