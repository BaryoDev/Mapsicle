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
        /// Mapping the instance means its own members too, which is what
        /// <c>Map&lt;TDest&gt;(object)</c> has always done with a pair registered for a base type.
        /// </summary>
        [Fact]
        public void TheTypedEntryPointsMapMembersOnlyTheInstanceHas()
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FncUser, FncAdminView>().ForMember(d => d.Password, o => o.Ignore())).CreateMapper();
            FncAdmin Admin() => new() { Name = "root", Password = "hunter2", Level = 9 };

            var untyped = mapper.Map<FncAdminView>(Admin())!;
            var typed = mapper.Map<FncUser, FncAdminView>(Admin())!;
            var inPlace = mapper.Map<FncUser, FncAdminView>(Admin(), new FncAdminView());

            Assert.All(new[] { untyped, typed, inPlace }, view =>
            {
                Assert.Equal("root", view.Name);
                Assert.Equal(9, view.Level);
                Assert.Null(view.Password);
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

            Assert.Equal("root", ontoBase.Name);
            Assert.Null(ontoBase.Email);
            Assert.Equal("root", ontoDerived.Name);
            Assert.Equal(9, ontoDerived.Level);
            Assert.Null(ontoDerived.Password);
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

            Assert.InRange(constructed, 2, Mapper.MaxDepth + 2);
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
        private static void OnANewThread(Action body)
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
            });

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
                Assert.InRange(clean, 2, Mapper.MaxDepth + 2);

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
    }
}
