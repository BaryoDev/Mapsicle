using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Mapsicle.Performance.Tests
{
    /// <summary>
    /// Allocation budgets for warm mapping paths.
    ///
    /// These are the gate behind the word "high-performance" in the package description. They fail
    /// when a change puts reflection, boxing, a closure or a LINQ operator on a per-call path. They
    /// deliberately measure bytes rather than time: allocation is deterministic, wall-clock on a
    /// hosted runner is not.
    ///
    /// Budgets are the measured value plus headroom for a boxed field or two, not a round number
    /// pulled out of the air. If your change moves one, move it in the same commit and say why.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class AllocationBudgetTests
    {
        public class Source
        {
            public int Id { get; set; }
            public string FirstName { get; set; } = "";
            public string LastName { get; set; } = "";
            public string Email { get; set; } = "";
            public bool IsActive { get; set; }
        }

        public class Dest
        {
            public int Id { get; set; }
            public string FirstName { get; set; } = "";
            public string LastName { get; set; } = "";
            public string Email { get; set; } = "";
            public bool IsActive { get; set; }
        }

        public class Nested
        {
            public int Id { get; set; }
            public Address? Address { get; set; }
        }

        public class Address
        {
            public string City { get; set; } = "";
        }

        public class FlatDest
        {
            public int Id { get; set; }
            public string AddressCity { get; set; } = "";
        }

        private static Source NewSource() => new()
        {
            Id = 1,
            FirstName = "Ada",
            LastName = "Lovelace",
            Email = "ada@example.com",
            IsActive = true
        };

        /// <summary>
        /// Runs the action once to warm every cache, then measures allocation across
        /// <paramref name="iterations"/> calls on this thread only.
        /// </summary>
        private static long BytesPerCall(Action action, int iterations = 10_000)
        {
            action();
            action();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations; i++)
            {
                action();
            }
            var after = GC.GetAllocatedBytesForCurrentThread();

            return (after - before) / iterations;
        }

        [Fact]
        public void TypedMapTo_AllocatesOnlyTheDestination()
        {
            var source = NewSource();

            var bytes = BytesPerCall(() => source.MapTo<Source, Dest>());

            // Dest is 5 fields: object header + 3 references + int + bool, padded. Measured 48 B.
            // Anything above this budget means something other than the destination is being
            // allocated per call: a boxed value, a closure, a params array, a LINQ enumerator.
            Assert.True(bytes <= 64, $"MapTo<TSource,TDest> allocated {bytes} B/call, budget 64 B");
        }

        [Fact]
        public void UntypedMapTo_AllocatesOnlyTheDestination()
        {
            var source = NewSource();

            var bytes = BytesPerCall(() => source.MapTo<Dest>());

            Assert.True(bytes <= 64, $"MapTo<T>(object) allocated {bytes} B/call, budget 64 B");
        }

        public class OtherSource
        {
            public int Id { get; set; }
            public string FirstName { get; set; } = "";
        }

        [Fact]
        public void AlternatingSourceTypes_AllocateOnlyTheDestination()
        {
            object first = NewSource();
            object second = new OtherSource { Id = 2, FirstName = "Grace" };

            var bytes = BytesPerCall(() =>
            {
                first.MapTo<Dest>();
                second.MapTo<Dest>();
            });

            // Two destinations of 48 B. What the mapper keeps about the last source type must not
            // be built again each time the type changes.
            Assert.True(bytes <= 96, $"two maps from alternating source types allocated {bytes} B, budget 96 B");
        }

        [Fact]
        public void MapIntoExistingDestination_AllocatesNothing()
        {
            var source = NewSource();
            var destination = new Dest();

            var bytes = BytesPerCall(() => source.Map(destination));

            // Nothing is constructed here, so the only correct answer is zero.
            Assert.True(bytes == 0, $"Map(destination) allocated {bytes} B/call, budget 0 B");
        }

        public record Wide(string A, string B, string C, string D, int E, int F, int G, bool H);

        [Fact]
        public void DictionaryToARecord_ReadsNoAttributesPerCall()
        {
            IDictionary<string, object?> row = new Dictionary<string, object?>
            {
                ["A"] = "a",
                ["B"] = "b",
                ["C"] = "c",
                ["D"] = "d",
                ["E"] = 1,
                ["F"] = 2,
                ["G"] = 3,
                ["H"] = true
            };

            var bytes = BytesPerCall(() => row.MapTo<Wide>());

            // Measured 2,616 B on net8.0 and 2,680 B on net10.0. This door has no compiled plan and
            // picks its constructor on every call, which is most of that. Asking each parameter's
            // property for [IgnoreMap] on every call as well made it 3,384 B on net8.0.
            Assert.True(bytes <= 2_900, $"MapTo<T>(dictionary) into a record allocated {bytes} B/call, budget 2,900 B");
        }

        [Fact]
        public void Flattening_AllocatesOnlyTheDestination()
        {
            var source = new Nested { Id = 1, Address = new Address { City = "Cebu" } };

            var bytes = BytesPerCall(() => source.MapTo<Nested, FlatDest>());

            // Measured 32 B. Flattening is compiled into the expression tree, so the null check on
            // the parent must not cost an allocation.
            Assert.True(bytes <= 48, $"Flattened MapTo allocated {bytes} B/call, budget 48 B");
        }

        [Fact]
        public void CollectionMapping_AllocatesListPlusItems()
        {
            var sources = Enumerable.Range(0, 100).Select(_ => NewSource()).ToList();

            var bytes = BytesPerCall(() => sources.MapTo<Source, Dest>(), iterations: 200);

            // 100 destinations plus one pre-sized List<Dest>. Measured 5,696 B.
            // A budget here catches a per-item closure or a re-created mapper delegate, both of
            // which would multiply this number rather than nudge it.
            Assert.True(bytes <= 7_000, $"Collection of 100 allocated {bytes} B/call, budget 7,000 B");
        }

        [Fact]
        public void UntypedCollectionMapOfAList_AllocatesOnlyTheListAndItems()
        {
            var sources = Enumerable.Range(0, 100).Select(_ => NewSource()).ToList();

            var bytes = BytesPerCall(() => sources.MapTo<Dest>(), iterations: 200);

            // 100 destinations at 48 B plus one pre-sized List<Dest> is 5,656 B. Enumerating the
            // List through the non-generic IEnumerable boxed its struct enumerator, 40 B per call
            // that neither the items nor the list account for; a List or single-dimension array is
            // walked by index instead. The budget sits below the boxed number on purpose.
            Assert.True(bytes <= 5_672, $"Untyped collection of 100 allocated {bytes} B/call, budget 5,672 B");
        }

        [Fact]
        public void UntypedCollectionMapOfAnArray_AllocatesOnlyTheListAndItems()
        {
            var sources = Enumerable.Range(0, 100).Select(_ => NewSource()).ToArray();

            var bytes = BytesPerCall(() => sources.MapTo<Dest>(), iterations: 200);

            Assert.True(bytes <= 5_672, $"Untyped collection of 100 allocated {bytes} B/call, budget 5,672 B");
        }

        public class LinkNode { public string Name { get; set; } = ""; public LinkNode? Next { get; set; } }
        public class LinkNodeDto { public string Name { get; set; } = ""; public LinkNodeDto? Next { get; set; } }

        [Fact]
        public void FactoryListOfATypeThatCanHoldItself_AllocatesOneFrameAnItem()
        {
            // A node can hold a node, so each item is a level on the factory's path, with a frame
            // and a copy of the execution context, so a task started inside an item sees it:
            // measured 121 B an item beyond the core. 2.6.0 spent nothing per item and kept the
            // item where a task, a captured context or a second factory lost it. A list of a type
            // that cannot reach itself pays nothing per item.
            var nodes = Enumerable.Range(0, 100).Select(i => new LinkNode { Name = "n" + i }).ToList();
            var factory = MapperFactory.Create();

            var core = BytesPerCall(() => nodes.MapTo<LinkNodeDto>(), iterations: 200);
            var instance = BytesPerCall(() => factory.MapTo<LinkNodeDto>(nodes), iterations: 200);

            // 125 B an item, and 256 B for the list enumerator the factory boxes and the capacity it sizes.
            Assert.True(instance <= core + 100 * 125 + 256, $"Factory list of 100 nodes allocated {instance} B/call, the core {core} B/call");
        }

        [Fact]
        public void FactorySingleMap_AllocatesOneFrame()
        {
            // Every map is a level on the factory's path, so the depth a getter that maps again
            // reaches is on the path and not only on one thread: one frame and one copy of the
            // execution context, measured 121 B beyond the core. 2.6.0 spent 257 B.
            var factory = MapperFactory.Create();
            var source = NewSource();

            var core = BytesPerCall(() => source.MapTo<Dest>());
            var instance = BytesPerCall(() => factory.MapTo<Dest>(source));

            Assert.True(instance <= core + 128, $"Factory MapTo allocated {instance} B/call, the core {core} B/call");
        }

        [Fact]
        public void FactorySingleMapOfATypeThatCanHoldItself_AllocatesOneFrame()
        {
            // A node can lead back to itself, so its map is published for any task a getter starts
            // inside it: one frame and one copy of the execution context, measured 152 B with the
            // 32 B destination. 2.6.0 spent 328 B. A frame per map is the price of a task seeing
            // exactly the maps open when it started.
            var factory = MapperFactory.Create();
            var node = new LinkNode { Name = "n" };

            var bytes = BytesPerCall(() => factory.MapTo<LinkNodeDto>(node));

            Assert.True(bytes <= 200, $"Factory MapTo of a node allocated {bytes} B/call, budget 200 B");
        }

        [Fact]
        public void FactorySingleMapOfATypeThatCanHoldItself_WithPreserveReferences_HasABudgetOfItsOwn()
        {
            // On, the call keeps a table of the objects it built, so a later reference to the same
            // instance gets the same object: measured 529 B with the 32 B destination. Off, the
            // budget above holds.
            var factory = MapperFactory.Create(new MapperOptions { PreserveReferences = true });
            var node = new LinkNode { Name = "n" };

            var bytes = BytesPerCall(() => factory.MapTo<LinkNodeDto>(node));

            Assert.True(bytes <= 600, $"Factory MapTo of a node with PreserveReferences allocated {bytes} B/call, budget 600 B");
        }

        [Fact]
        public void WarmMapping_DoesNotGrowTheCache()
        {
            Mapper.ClearCache();
            var source = NewSource();

            _ = source.MapTo<Dest>();
            var afterFirst = Mapper.CacheInfo().Total;

            for (var i = 0; i < 1_000; i++)
            {
                _ = source.MapTo<Dest>();
            }

            // A change that keys the cache on something per-call (a new tuple, a boxed key, the
            // instance rather than the type) shows up here as unbounded growth.
            Assert.Equal(afterFirst, Mapper.CacheInfo().Total);
        }
        /// <summary>
        /// Mapsicle.Fluent's in-place map, which used to reflect on every call.
        /// </summary>
        /// <remarks>
        /// Measured at 616 B/call and roughly 33x the core before the property pairing was resolved
        /// once per type pair and the assignment compiled. Zero is now the correct number, so the
        /// budget is zero: this path writes into an object the caller already owns and has nothing
        /// legitimate to allocate. Any allocation here means the reflection came back.
        /// </remarks>
        [Fact]
        public void FluentInPlaceMap_AllocatesNothing()
        {
            var config = new Mapsicle.Fluent.MapperConfiguration(c => c.CreateMap<Source, Dest>());
            var mapper = config.CreateMapper();
            var source = NewSource();
            var destination = new Dest();

            var bytes = BytesPerCall(() => mapper.Map(source, destination));

            Assert.True(bytes == 0, $"Fluent Map(source, destination) allocated {bytes} B/call, budget 0 B");
        }

        /// <summary>
        /// The same pairing is resolved once, not once per call.
        /// </summary>
        [Fact]
        public void FluentInPlaceMap_ProducesTheSameResultOnEveryCall()
        {
            var config = new Mapsicle.Fluent.MapperConfiguration(c => c.CreateMap<Source, Dest>());
            var mapper = config.CreateMapper();
            var source = NewSource();

            var first = mapper.Map(source, new Dest());
            var hundredth = new Dest();
            for (var i = 0; i < 100; i++)
            {
                hundredth = mapper.Map(source, new Dest());
            }

            // Asserted against the source, not just against each other. Comparing the two
            // destinations only proves determinism, and a plan whose every Step.Assign is null
            // leaves both at their field initializers and satisfies that comparison.
            Assert.Equal(source.FirstName, first.FirstName);
            Assert.Equal(source.Email, first.Email);
            Assert.Equal(source.IsActive, first.IsActive);

            Assert.Equal(first.FirstName, hundredth.FirstName);
            Assert.Equal(first.Email, hundredth.Email);
            Assert.Equal(first.IsActive, hundredth.IsActive);
        }

        public class FluentOwner
        {
            public string Name { get; set; } = "";
            public string? Secret { get; set; }
        }

        public class FluentOwnerDto
        {
            public string Name { get; set; } = "";
            public string? Secret { get; set; }
        }

        public class FluentParent
        {
            public int Id { get; set; }
            public FluentOwner? Owner { get; set; }
        }

        public class FluentParentDto
        {
            public int Id { get; set; }
            public FluentOwnerDto? Owner { get; set; }
        }

        private static Mapsicle.Fluent.IMapper FluentIgnoringTheNestedSecret() =>
            new Mapsicle.Fluent.MapperConfiguration(c =>
            {
                c.CreateMap<FluentOwner, FluentOwnerDto>().ForMember(d => d.Secret, o => o.Ignore());
                c.CreateMap<FluentParent, FluentParentDto>();
            }).CreateMapper();

        /// <summary>
        /// A nested member whose pair is configured maps through that configuration, and doing so
        /// allocates the two destinations and nothing else.
        /// </summary>
        /// <remarks>
        /// The nested member used to go to the core mapper, which skipped the configuration and
        /// also allocated exactly the two destinations. Applying the configuration must not cost a
        /// plan lookup result, a closure or a box per call on top of that.
        /// </remarks>
        [Fact]
        public void FluentNestedConfiguredMember_AllocatesOnlyTheTwoDestinations()
        {
            var mapper = FluentIgnoringTheNestedSecret();
            var source = new FluentParent { Id = 1, Owner = new FluentOwner { Name = "Ada", Secret = "s" } };

            var mapped = mapper.Map<FluentParentDto>(source)!;
            Assert.Equal("Ada", mapped.Owner!.Name);
            Assert.Null(mapped.Owner.Secret);

            var bytes = BytesPerCall(() => mapper.Map<FluentParentDto>(source));

            // FluentParentDto and FluentOwnerDto are 32 B each. Measured 64 B, the same as before
            // the nested member went through the configuration.
            Assert.True(bytes <= 80, $"Fluent Map with a nested configured member allocated {bytes} B/call, budget 80 B");
        }

        [Fact]
        public void FluentInPlaceMapWithANestedConfiguredMember_AllocatesOnlyTheNestedDestination()
        {
            var mapper = FluentIgnoringTheNestedSecret();
            var source = new FluentParent { Id = 1, Owner = new FluentOwner { Name = "Ada", Secret = "s" } };
            var destination = new FluentParentDto();

            mapper.Map(source, destination);
            Assert.Equal("Ada", destination.Owner!.Name);
            Assert.Null(destination.Owner.Secret);

            var bytes = BytesPerCall(() => mapper.Map(source, destination));

            // The nested FluentOwnerDto is constructed on every call and is 32 B. Measured 32 B.
            Assert.True(bytes <= 48, $"Fluent Map(source, destination) with a nested configured member allocated {bytes} B/call, budget 48 B");
        }

        public class FluentKeeperOwner : FluentOwner
        {
        }

        public class FluentTenantOwner : FluentOwner
        {
        }

        /// <summary>
        /// A nested member remembers the plan for the runtime type it held on the call before.
        /// Holding that type again costs nothing, and another type costs the 32 B that
        /// remembers its plan.
        /// </summary>
        [Fact]
        public void FluentNestedMemberHoldingADerivedType_PaysOnlyWhenTheTypeChanges()
        {
            var mapper = FluentIgnoringTheNestedSecret();
            var keeper = new FluentParent { Id = 1, Owner = new FluentKeeperOwner { Name = "Ada", Secret = "s" } };
            var tenant = new FluentParent { Id = 2, Owner = new FluentTenantOwner { Name = "Bob", Secret = "s" } };

            Assert.Null(mapper.Map<FluentParentDto>(keeper)!.Owner!.Secret);
            Assert.Null(mapper.Map<FluentParentDto>(tenant)!.Owner!.Secret);

            var same = BytesPerCall(() =>
            {
                mapper.Map<FluentParentDto>(keeper);
                mapper.Map<FluentParentDto>(keeper);
            });
            var alternating = BytesPerCall(() =>
            {
                mapper.Map<FluentParentDto>(keeper);
                mapper.Map<FluentParentDto>(tenant);
            });

            // Two calls of two 32 B destinations each. Measured 128 B, what the declared type costs.
            Assert.True(same <= 160, $"Two Fluent maps of a nested member holding one derived type allocated {same} B, budget 160 B");

            // Each of the two calls finds another type than the call before. Measured 64 B more.
            Assert.True(alternating - same <= 64, $"Two Fluent maps of a nested member that changes type allocated {alternating - same} B more than two that do not, budget 64 B");
        }

        /// <summary>
        /// The typed entry point reads the type of the instance to pick the pair. For an instance
        /// of exactly the type it was given, that costs nothing over the untyped entry point.
        /// </summary>
        [Fact]
        public void FluentTypedMapOfTheNamedType_AllocatesOnlyTheTwoDestinations()
        {
            var mapper = FluentIgnoringTheNestedSecret();
            var source = new FluentParent { Id = 1, Owner = new FluentOwner { Name = "Ada", Secret = "s" } };

            var mapped = mapper.Map<FluentParent, FluentParentDto>(source)!;
            Assert.Equal("Ada", mapped.Owner!.Name);
            Assert.Null(mapped.Owner.Secret);

            var bytes = BytesPerCall(() => mapper.Map<FluentParent, FluentParentDto>(source));

            // Measured 64 B, the same as Map<FluentParentDto>(source).
            Assert.True(bytes <= 80, $"Fluent Map<TSource, TDest> with a nested configured member allocated {bytes} B/call, budget 80 B");
        }

        public class FluentGroup
        {
            public FluentOwner? Owner { get; set; }
            public List<FluentOwner> Others { get; set; } = new();
        }

        public class FluentGroupDto
        {
            public FluentOwnerDto? Owner { get; set; }
            public List<FluentOwnerDto> Others { get; set; } = new();
        }

        private static FluentGroup GroupOfFour() => new()
        {
            Owner = new FluentOwner { Name = "Ada", Secret = "s" },
            Others =
            {
                new FluentOwner { Name = "Bea", Secret = "s" },
                new FluentOwner { Name = "Cy", Secret = "s" },
                new FluentOwner { Name = "Di", Secret = "s" },
            },
        };

        /// <summary>
        /// A nested list of a configured pair allocates the list and its elements, which is what
        /// the core mapper allocates for the same graph.
        /// </summary>
        /// <remarks>
        /// The fluent element loop enumerated the source through the non-generic interface, which
        /// boxes a list's enumerator: 40 B on every nested list, on top of what the core spends.
        /// </remarks>
        [Fact]
        public void FluentNestedListOfAConfiguredPair_AllocatesWhatTheCoreDoesForTheSameGraph()
        {
            var mapper = new Mapsicle.Fluent.MapperConfiguration(c =>
                c.CreateMap<FluentOwner, FluentOwnerDto>().ForMember(d => d.Secret, o => o.Ignore())).CreateMapper();
            var source = GroupOfFour();

            var mapped = mapper.Map<FluentGroupDto>(source)!;
            Assert.Equal("Di", mapped.Others[2].Name);
            Assert.Null(mapped.Others[2].Secret);
            Assert.Null(mapped.Owner!.Secret);

            var fluent = BytesPerCall(() => mapper.Map<FluentGroupDto>(source));
            var core = BytesPerCall(() => source.MapTo<FluentGroupDto>());

            // Measured 272 B on both. It was 312 B against 272 B.
            Assert.True(fluent <= core + 16, $"Fluent Map with a nested list of a configured pair allocated {fluent} B/call, the core {core} B/call");
        }

        /// <summary>
        /// A converter to string makes every type with a string member a candidate for nested
        /// configuration, so a pair the converter never applies to goes through the fluent
        /// mapper's nested call. That call allocates nothing the core does not.
        /// </summary>
        [Fact]
        public void FluentConverterToString_LeavesAnUnrelatedPairAtWhatTheCoreAllocates()
        {
            var mapper = new Mapsicle.Fluent.MapperConfiguration(c =>
                c.CreateConverter<Guid, string>(id => id.ToString("N"))).CreateMapper();
            var source = GroupOfFour();

            var mapped = mapper.Map<FluentGroupDto>(source)!;
            Assert.Equal("Di", mapped.Others[2].Name);
            Assert.Equal("s", mapped.Owner!.Secret);

            var fluent = BytesPerCall(() => mapper.Map<FluentGroupDto>(source));
            var core = BytesPerCall(() => source.MapTo<FluentGroupDto>());

            // Measured 272 B on both. It was 312 B against 272 B, the boxed list enumerator again.
            Assert.True(fluent <= core + 16, $"Fluent Map of a pair no converter applies to allocated {fluent} B/call, the core {core} B/call");
        }
    }
}
