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

        public class FncOrder
        {
            public int Id { get; set; }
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

            // The ceiling is where the mapper starts looking for a repeated instance, and one more
            // turn of the cycle is what it takes to see one.
            Assert.InRange(levels, 2, Mapper.MaxDepth + 2);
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
    }
}
