using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// One order aggregate carrying every shape that makes real mapping hard, mapped in one call.
    /// </summary>
    /// <remarks>
    /// The rest of the suite tests one behaviour at a time, which is the right way to localise a
    /// failure and the wrong way to find one that only appears when several meet. This file is the
    /// other half: a single realistic graph with three levels of nesting, a collection inside a
    /// collection, a polymorphic list, an enum widening to a string, a dictionary, a nullable, a
    /// self referencing category and a cycle from the order back to itself through its customer.
    ///
    /// It came from running the same aggregate through Mapsicle, AutoMapper and Mapperly. On the
    /// cycle the three do three different things, measured on .NET 8 Release with a destination that
    /// exposes the back reference: Mapperly follows it until the stack overflows and the process
    /// aborts; AutoMapper preserves the reference, so the mapped object is its own
    /// Customer.Orders[0] and the cycle survives intact; Mapsicle expands it to a depth ceiling,
    /// fifteen levels, and stops.
    ///
    /// Mapsicle terminates and returns something usable, which is what this file keeps. It is worth
    /// being straight that AutoMapper's answer is the better one: the output has the same shape as
    /// the input, where Mapsicle's holds fifteen distinct copies of one object.
    ///
    /// Three level flattening is asserted here now. It was not when this file was written: the
    /// assertion recorded the empty string and cited issue #56, and inverting it is what closing
    /// that issue looked like.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class ComplexAggregateTests
    {
        public enum CxState { Draft, Shipped }
        public enum CxChannel { Web, Mobile }

        public class CxMoney { public decimal Amount { get; set; } public string Currency { get; set; } = "PHP"; }
        public class CxMoneyDto { public decimal Amount { get; set; } public string Currency { get; set; } = ""; }

        public class CxCountry { public string Iso { get; set; } = ""; }
        public class CxCountryDto { public string Iso { get; set; } = ""; }

        public class CxAddress { public string City { get; set; } = ""; public CxCountry Country { get; set; } = new(); }
        public class CxAddressDto { public string City { get; set; } = ""; public CxCountryDto Country { get; set; } = new(); }

        public class CxCustomer
        {
            public string FullName { get; set; } = "";
            public CxAddress Address { get; set; } = new();
            public List<CxOrder> Orders { get; set; } = new();
        }

        public class CxCustomerDto
        {
            public string FullName { get; set; } = "";
            public CxAddressDto Address { get; set; } = new();
            public List<CxOrderDto> Orders { get; set; } = new();
        }

        public abstract class CxPayment { public CxMoney Amount { get; set; } = new(); }
        public class CxCard : CxPayment { public string Last4 { get; set; } = ""; }
        public class CxWallet : CxPayment { public string Provider { get; set; } = ""; }
        public class CxPaymentDto { public CxMoneyDto Amount { get; set; } = new(); }

        public class CxCategory { public string Name { get; set; } = ""; public CxCategory? Parent { get; set; } }
        public class CxCategoryDto { public string Name { get; set; } = ""; }

        public class CxProduct { public string Sku { get; set; } = ""; public CxCategory Category { get; set; } = new(); }
        public class CxProductDto { public string Sku { get; set; } = ""; public CxCategoryDto Category { get; set; } = new(); }

        public class CxDiscount { public string Code { get; set; } = ""; }
        public class CxDiscountDto { public string Code { get; set; } = ""; }

        public class CxLine
        {
            public int Quantity { get; set; }
            public CxProduct Product { get; set; } = new();
            public List<CxDiscount> Discounts { get; set; } = new();
        }

        public class CxLineDto
        {
            public int Quantity { get; set; }
            public CxProductDto Product { get; set; } = new();
            public List<CxDiscountDto> Discounts { get; set; } = new();
        }

        public class CxOrder
        {
            public int Id { get; set; }
            public CxState State { get; set; }
            public CxChannel Channel { get; set; }
            public CxCustomer Customer { get; set; } = new();
            public List<CxLine> Lines { get; set; } = new();
            public List<CxPayment> Payments { get; set; } = new();
            public DateTime? ShippedOn { get; set; }
            public Dictionary<string, string> Metadata { get; set; } = new();
        }

        public class CxOrderDto
        {
            public long Id { get; set; }
            public string State { get; set; } = "";
            public CxChannel Channel { get; set; }
            public CxCustomerDto Customer { get; set; } = new();
            public List<CxLineDto> Lines { get; set; } = new();
            public List<CxPaymentDto> Payments { get; set; } = new();
            public DateTime? ShippedOn { get; set; }
            public Dictionary<string, string> Metadata { get; set; } = new();
            public string CustomerFullName { get; set; } = "";
            public string CustomerAddressCity { get; set; } = "";
        }

        private static CxOrder Build()
        {
            var electronics = new CxCategory { Name = "Electronics" };
            var phones = new CxCategory { Name = "Phones", Parent = electronics };

            var customer = new CxCustomer
            {
                FullName = "Ada Lovelace",
                Address = new CxAddress { City = "Cebu", Country = new CxCountry { Iso = "PH" } },
            };

            var order = new CxOrder
            {
                Id = 1001,
                State = CxState.Shipped,
                Channel = CxChannel.Mobile,
                Customer = customer,
                ShippedOn = new DateTime(2026, 8, 31),
                Metadata = { ["source"] = "campaign-7" },
                Lines =
                {
                    new CxLine
                    {
                        Quantity = 2,
                        Product = new CxProduct { Sku = "PH-1", Category = phones },
                        Discounts = { new CxDiscount { Code = "LAUNCH" } },
                    },
                    new CxLine { Quantity = 1, Product = new CxProduct { Sku = "AC-9", Category = electronics } },
                },
                Payments =
                {
                    new CxCard { Last4 = "4242", Amount = new CxMoney { Amount = 20000m } },
                    new CxWallet { Provider = "GCash", Amount = new CxMoney { Amount = 4999.50m } },
                },
            };

            customer.Orders.Add(order);
            return order;
        }

        [Fact]
        public void TheWholeAggregateMapsInOneCall()
        {
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.NotNull(dto);
            Assert.Equal(1001L, dto!.Id);                       // widening
            Assert.Equal("Shipped", dto.State);                 // enum to string
            Assert.Equal(CxChannel.Mobile, dto.Channel);        // enum to enum
            Assert.Equal(new DateTime(2026, 8, 31), dto.ShippedOn);
        }

        [Fact]
        public void ThreeLevelsOfNestingSurvive()
        {
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal("Cebu", dto!.Customer.Address.City);
            Assert.Equal("PH", dto.Customer.Address.Country.Iso);
        }

        [Fact]
        public void ACollectionInsideACollectionSurvives()
        {
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal(2, dto!.Lines.Count);
            Assert.Equal("PH-1", dto.Lines[0].Product.Sku);
            Assert.Equal("Phones", dto.Lines[0].Product.Category.Name);
            Assert.Single(dto.Lines[0].Discounts);
            Assert.Equal("LAUNCH", dto.Lines[0].Discounts[0].Code);
            Assert.Empty(dto.Lines[1].Discounts);
        }

        [Fact]
        public void APolymorphicCollectionMapsItsSharedMembers()
        {
            // The list is declared as the abstract base and holds two derived types. Only what the
            // destination declares is mapped, and neither element is dropped.
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal(2, dto!.Payments.Count);
            Assert.Equal(20000m, dto.Payments[0].Amount.Amount);
            Assert.Equal(4999.50m, dto.Payments[1].Amount.Amount);
        }

        [Fact]
        public void ADictionaryMemberIsCarried()
        {
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Single(dto!.Metadata);
            Assert.Equal("campaign-7", dto.Metadata["source"]);
        }

        [Fact]
        public void ACycleTerminatesAndReturnsAUsableObject()
        {
            // Order to Customer to Orders to Order. Mapperly overflows the stack on this graph and
            // takes the process with it, and AutoMapper builds past fifty levels without stopping.
            // The requirement here is narrow and worth stating: it comes back, and what it comes
            // back with is usable at the top.
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.NotNull(dto);
            Assert.Equal(1001L, dto!.Id);
            Assert.Equal("Ada Lovelace", dto.Customer.FullName);

            var depth = 0;
            var cursor = dto;
            while (cursor?.Customer?.Orders is { Count: > 0 } && depth < 200)
            {
                cursor = cursor.Customer.Orders[0];
                depth++;
            }

            Assert.True(depth < 200, $"the cycle did not terminate, reached depth {depth}");
        }

        [Fact]
        public void ASelfReferencingCategoryDoesNotPreventMapping()
        {
            // Category.Parent points at another Category. The destination has no Parent, so nothing
            // should follow it, but the builder still has to cope with the type.
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal("Phones", dto!.Lines[0].Product.Category.Name);
            Assert.Equal("Electronics", dto.Lines[1].Product.Category.Name);
        }

        [Fact]
        public void TwoLevelFlatteningResolves()
        {
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal("Ada Lovelace", dto!.CustomerFullName);
        }

        [Fact]
        public void ThreeLevelFlatteningResolves()
        {
            // This asserted the empty string and cited issue #56, because flattening descended one
            // level and left the member at its initialiser while AutoMapper and Mapperly both
            // filled it. Inverting it is what closing #56 looked like.
            Mapper.ClearCache();

            var dto = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal("Cebu", dto!.CustomerAddressCity);
        }

        [Fact]
        public void MappingTheSameAggregateTwiceAgrees()
        {
            // The second map runs against a warm cache and a compiled loop. Nothing about the graph
            // changed, so nothing about the result should.
            Mapper.ClearCache();

            var first = ((object)Build()).MapTo<CxOrderDto>();
            var second = ((object)Build()).MapTo<CxOrderDto>();

            Assert.Equal(first!.Id, second!.Id);
            Assert.Equal(first.State, second.State);
            Assert.Equal(first.Lines.Count, second.Lines.Count);
            Assert.Equal(first.Lines[0].Discounts.Count, second.Lines[0].Discounts.Count);
            Assert.Equal(first.Customer.Address.Country.Iso, second.Customer.Address.Country.Iso);
        }

        [Fact]
        public void MappingACollectionOfAggregatesAgreesWithMappingOneAtATime()
        {
            // The compiled list loop takes a different path from the single object door, and this
            // aggregate is the hardest element type in the suite to hand it.
            Mapper.ClearCache();

            var orders = new List<CxOrder> { Build(), Build(), Build() };

            var viaCollection = ((System.Collections.IEnumerable)orders).MapTo<CxOrderDto>();
            var oneAtATime = orders.Select(o => ((object)o).MapTo<CxOrderDto>()).ToList();

            Assert.Equal(3, viaCollection.Count);
            Assert.Equal(oneAtATime.Select(d => d!.Id), viaCollection.Select(d => d.Id));
            Assert.Equal(oneAtATime.Select(d => d!.State), viaCollection.Select(d => d.State));
            Assert.Equal(
                oneAtATime.Select(d => d!.Lines[0].Product.Category.Name),
                viaCollection.Select(d => d.Lines[0].Product.Category.Name));
        }
        public class CxChain { public int Depth { get; set; } public CxChain? Next { get; set; } }
        public class CxChainDto { public int Depth { get; set; } public CxChainDto? Next { get; set; } }

        [Fact]
        public void ADeepGraphWithNoCycleIsNotTruncated()
        {
            // The depth counter could not tell a cycle from a deep graph, so it treated them the
            // same and lost real data: a two hundred element chain came back holding thirty two,
            // silently, while both source generators returned all two hundred. The counter now only
            // decides when to start checking, and what stops the walk is a repeated instance.
            Mapper.ClearCache();

            var head = new CxChain { Depth = 0 };
            var cursor = head;
            for (var i = 1; i < 200; i++)
            {
                cursor.Next = new CxChain { Depth = i };
                cursor = cursor.Next;
            }

            var dto = ((object)head).MapTo<CxChainDto>();

            var depth = 0;
            var walk = dto;
            while (walk?.Next is not null) { walk = walk.Next; depth++; }

            Assert.Equal(199, depth);
            Assert.Equal(199, walk!.Depth);
        }

        public class CxSelf { public int Id { get; set; } public CxSelf? Parent { get; set; } }
        public class CxSelfDto { public int Id { get; set; } public CxSelfDto? Parent { get; set; } }

        [Fact]
        public void AnInstanceThatIsItsOwnParentStillTerminates()
        {
            // The positive control for the test above. Removing the truncation must not remove the
            // termination: without the instance check this recurses until the stack ends, which is
            // what both source generators do on this shape.
            Mapper.ClearCache();

            var node = new CxSelf { Id = 1 };
            node.Parent = node;

            var dto = ((object)node).MapTo<CxSelfDto>();

            Assert.NotNull(dto);
            Assert.Equal(1, dto!.Id);

            var depth = 0;
            var walk = dto;
            while (walk?.Parent is not null && depth < 10_000) { walk = walk.Parent; depth++; }

            Assert.True(depth < 10_000, $"the self reference did not terminate, reached {depth}");
        }

        // ---- A cycle with more than one child per level ------------------------------------------

        public class FanCustomer
        {
            public string Name { get; set; } = "";
            public List<FanOrder> Orders { get; set; } = new();
        }

        public class FanOrder
        {
            public int Id { get; set; }
            public FanCustomer? Customer { get; set; }
        }

        public class FanCustomerDto
        {
            public static int Built;
            public FanCustomerDto() { Built++; }
            public string Name { get; set; } = "";
            public List<FanOrderDto> Orders { get; set; } = new();
        }

        public class FanOrderDto
        {
            public int Id { get; set; }
            public FanCustomerDto? Customer { get; set; }
        }

        public class FanTree
        {
            public static int Built;
            public FanTree() { Built++; }
            public string Name { get; set; } = "";
            public List<FanTree> Children { get; set; } = new();
        }

        public class FanTreeDto
        {
            public static int Built;
            public FanTreeDto() { Built++; }
            public string Name { get; set; } = "";
            public List<FanTreeDto> Children { get; set; } = new();
        }

        // What entity framework hands back: one customer, and every order points at it.
        private static FanCustomer TwoOrders()
        {
            var customer = new FanCustomer { Name = "c" };
            customer.Orders.Add(new FanOrder { Id = 0, Customer = customer });
            customer.Orders.Add(new FanOrder { Id = 1, Customer = customer });
            return customer;
        }

        [Fact]
        public void ACycleThroughACollectionDoesNotMultiply()
        {
            // Below the ceiling nothing was checked, so each order expanded the whole customer
            // again: two orders built 131,071 customers and three did not return.
            Mapper.ClearCache();
            var customer = TwoOrders();
            FanCustomerDto.Built = 0;

            var dto = ((object)customer).MapTo<FanCustomerDto>();

            Assert.Equal(1, FanCustomerDto.Built);
            Assert.Equal("c", dto!.Name);
            Assert.Equal(new[] { 0, 1 }, dto.Orders.Select(o => o.Id));
            Assert.All(dto.Orders, o => Assert.Null(o.Customer));
        }

        [Fact]
        public void ACycleThroughACollectionDoesNotMultiplyOnTheTypedDoor()
        {
            Mapper.ClearCache();
            var customer = TwoOrders();
            FanCustomerDto.Built = 0;

            var dto = customer.MapTo<FanCustomer, FanCustomerDto>();

            Assert.Equal(1, FanCustomerDto.Built);
            Assert.Equal(new[] { 0, 1 }, dto!.Orders.Select(o => o.Id));
        }

        [Fact]
        public void ACycleThroughACollectionDoesNotMultiplyOnTheFactory()
        {
            var customer = TwoOrders();
            using var factory = MapperFactory.Create();
            FanCustomerDto.Built = 0;

            var dto = factory.MapTo<FanCustomerDto>(customer);

            Assert.Equal(1, FanCustomerDto.Built);
            Assert.Equal(new[] { 0, 1 }, dto!.Orders.Select(o => o.Id));
        }

        [Fact]
        public void AListOfTheOrdersMapsTheCustomerOncePerOrder()
        {
            Mapper.ClearCache();
            var customer = TwoOrders();
            FanCustomerDto.Built = 0;

            var dtos = customer.Orders.MapTo<FanOrderDto>();

            // Identity is not preserved, so each order gets its own copy of the customer. One each.
            Assert.Equal(2, FanCustomerDto.Built);
            Assert.All(dtos, o => Assert.Equal("c", o.Customer!.Name));
        }

        [Fact]
        public void AnOrderMapsItsCustomerAndTheOtherOrdersAndStopsAtItself()
        {
            Mapper.ClearCache();
            var customer = TwoOrders();

            var dto = ((object)customer.Orders[0]).MapTo<FanOrderDto>();

            Assert.Equal("c", dto!.Customer!.Name);
            Assert.Equal(2, dto.Customer.Orders.Count);

            // The order being mapped is where the cycle closes, and the other one is mapped.
            Assert.Null(dto.Customer.Orders[0]);
            Assert.Equal(1, dto.Customer.Orders[1].Id);
            Assert.Null(dto.Customer.Orders[1].Customer);
        }

        [Fact]
        public void ATreeHoldingItselfTwiceAmongItsChildrenStops()
        {
            // The cycle never leaves the list, so no nested member stands between two visits.
            Mapper.ClearCache();
            var root = new FanTree { Name = "root" };
            root.Children.Add(root);
            root.Children.Add(root);
            FanTreeDto.Built = 0;

            var dto = ((object)root).MapTo<FanTreeDto>();

            Assert.Equal(1, FanTreeDto.Built);
            Assert.Equal("root", dto!.Name);
            Assert.Equal(2, dto.Children.Count);
            Assert.All(dto.Children, Assert.Null);
        }

        [Fact]
        public void AnInstanceHeldTwiceWithNoCycleIsMappedBothTimes()
        {
            // The control for the tests above: the check is for an instance on the way down, not
            // for an instance seen before. Two references to one leaf are two mapped leaves.
            Mapper.ClearCache();
            var leaf = new FanTree { Name = "leaf" };
            var root = new FanTree { Name = "root", Children = { leaf, new FanTree { Name = "mid", Children = { leaf } }, leaf } };

            var dto = ((object)root).MapTo<FanTreeDto>();
            var again = ((object)root).MapTo<FanTreeDto>();

            Assert.Equal("leaf", dto!.Children[0].Name);
            Assert.Equal("leaf", dto.Children[1].Children[0].Name);
            Assert.Equal("leaf", dto.Children[2].Name);
            Assert.Equal("leaf", again!.Children[1].Children[0].Name);
        }

        [Fact]
        public void ATreeDeeperThanTheCeilingThroughListsMapsWhole()
        {
            // Each child is now entered as an instance, so past the ceiling it is checked against
            // the path. The list used to hold the level with nothing to check and stopped at 32.
            Mapper.ClearCache();
            var root = new FanTree { Name = "0" };
            var at = root;
            for (var i = 1; i < 60; i++)
            {
                var next = new FanTree { Name = i.ToString() };
                at.Children.Add(next);
                at = next;
            }

            var dto = ((object)root).MapTo<FanTreeDto>();

            var levels = 1;
            var walk = dto!;
            while (walk.Children.Count > 0) { walk = walk.Children[0]; levels++; }

            Assert.Equal(60, levels);
            Assert.Equal("59", walk.Name);
        }

        // ---- A cycle that closes only through a derived instance -----------------------------------
        // The owner's Pet is declared as a class with no way back, and the Dog held there adds one.
        // Judged by declared types alone the owner could not reach itself, so it repeated once
        // before the dog did, and an owner with eight such pets built 109,601 owners.

        public class FanPet { public string Name { get; set; } = ""; }
        public class FanDog : FanPet { public FanOwner? Owner { get; set; } }
        public class FanOwner { public FanPet? Pet { get; set; } }
        public class FanPetDto { public string Name { get; set; } = ""; public FanOwnerDto? Owner { get; set; } }
        public class FanOwnerDto { public FanPetDto? Pet { get; set; } }

        public class FanHerdDog : FanPet { public FanHerd? Owner { get; set; } }
        public class FanHerd { public List<FanPet> Pets { get; set; } = new(); }
        public class FanHerdPetDto { public string Name { get; set; } = ""; public FanHerdDto? Owner { get; set; } }
        public class FanHerdDto
        {
            public static int Built;
            public FanHerdDto() { Built++; }
            public List<FanHerdPetDto> Pets { get; set; } = new();
        }

        [Fact]
        public void ACycleThroughADerivedInstanceStopsAtTheFirstRepeatOnEveryDoor()
        {
            Mapper.ClearCache();
            var owner = new FanOwner();
            owner.Pet = new FanDog { Name = "Rex", Owner = owner };
            using var factory = MapperFactory.Create();

            foreach (var dto in new[] { ((object)owner).MapTo<FanOwnerDto>(), owner.MapTo<FanOwner, FanOwnerDto>(), factory.MapTo<FanOwnerDto>(owner) })
            {
                Assert.Equal("Rex", dto!.Pet!.Name);
                Assert.Null(dto.Pet.Owner);
            }
        }

        [Fact]
        public void ManyDerivedInstancesPointingBackDoNotMultiply()
        {
            Mapper.ClearCache();
            var herd = new FanHerd();
            for (var i = 0; i < 8; i++) herd.Pets.Add(new FanHerdDog { Name = "p" + i, Owner = herd });
            FanHerdDto.Built = 0;

            var dto = ((object)herd).MapTo<FanHerdDto>();

            Assert.Equal(1, FanHerdDto.Built);
            Assert.Equal(8, dto!.Pets.Count);
            Assert.All(dto.Pets, p => Assert.Null(p.Owner));
        }
    }
}
