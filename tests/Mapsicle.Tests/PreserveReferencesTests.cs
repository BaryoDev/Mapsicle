using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static Mapsicle.Tests.GraphWorkBoundTests;

namespace Mapsicle.Tests
{
    /// <summary>
    /// <see cref="Mapper.PreserveReferences"/> and <see cref="MapperOptions.PreserveReferences"/>
    /// on: one destination object per source instance and destination type in a call, and a
    /// reference back to an instance still being mapped holds that object. Off, nothing changes,
    /// which the rest of the suite shows by passing as it is. These count objects, never time.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class PreserveReferencesTests : IDisposable
    {
        private readonly bool _saved = Mapper.PreserveReferences;

        public PreserveReferencesTests() => Mapper.PreserveReferences = true;

        public void Dispose() => Mapper.PreserveReferences = _saved;

        internal static IMapperInstance Preserving(int? limit = null)
        {
            var options = new MapperOptions { PreserveReferences = true };
            if (limit is int l) options.MaxObjectsPerCall = l;
            return MapperFactory.Create(options);
        }

        /// <summary>Every node reachable from the root: how many distinct objects, and how many null links.</summary>
        internal static (int Distinct, int NullLinks) Walk(GwNodeDto root)
        {
            var seen = new HashSet<GwNodeDto>(ReferenceEqualityComparer.Instance) { root };
            var queue = new Queue<GwNodeDto>(seen);
            var nulls = 0;
            while (queue.Count > 0)
            {
                foreach (var link in queue.Dequeue().Links)
                {
                    if (link is null) nulls++;
                    else if (seen.Add(link)) queue.Enqueue(link);
                }
            }

            return (seen.Count, nulls);
        }

        internal static GwOwner Orders(int count)
        {
            var owner = new GwOwner { Name = "o" };
            for (var i = 0; i < count; i++) owner.Items.Add(new GwItem { Name = "i" + i, Owner = owner });
            return owner;
        }

        /// <summary>Distinct objects with no list: each node is one counted object and nothing else.</summary>
        public class PrTree { public string Name { get; set; } = ""; public PrTree? Left { get; set; } public PrTree? Right { get; set; } }

        public class PrTreeDto
        {
            public static int Built;
            public PrTreeDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public PrTreeDto? Left { get; set; }
            public PrTreeDto? Right { get; set; }
        }

        internal static PrTree Tree(int nodes)
        {
            var all = Enumerable.Range(0, nodes).Select(i => new PrTree { Name = "t" + i }).ToArray();
            for (var i = 1; i < nodes; i++)
            {
                var parent = all[(i - 1) / 2];
                if (i % 2 == 1) parent.Left = all[i];
                else parent.Right = all[i];
            }

            return all[0];
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void NineNodesThatEachLinkTheOthersBuildNineWithNoNullLink(Door door)
        {
            // Off, 109,601 copies, one per path, with a null wherever a path came back.
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { Complete(9) }, null, Preserving())[0]!;

            Assert.Equal(9, GwNodeDto.Built);
            Assert.Equal((9, 0), Walk(dto));
            Assert.Equal(8, dto.Links.Count);
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void TwelveNodesThatEachLinkTheOthersBuildTwelve(Door door)
        {
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { Complete(12) }, null, Preserving())[0]!;

            Assert.Equal(12, GwNodeDto.Built);
            Assert.Equal((12, 0), Walk(dto));
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void ALadderOfDiamondsBuildsEachNodeOnce(Door door)
        {
            // 2^30 paths to the end node and no cycle: 3 nodes a level and the end.
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { Ladder(30) }, null, Preserving())[0]!;

            Assert.Equal(91, GwNodeDto.Built);
            Assert.Same(dto.Links[0].Links[0], dto.Links[1].Links[0]);
        }

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void ALeafSharedByTwoParentsIsOneObject(Door door)
        {
            var leaf = new GwNode { Name = "leaf" };
            var root = new GwNode { Name = "root", Links = { new GwNode { Name = "a", Links = { leaf } }, new GwNode { Name = "b", Links = { leaf } } } };
            GwNodeDto.Built = 0;

            var dto = Through(door, new[] { root }, null, Preserving())[0]!;

            Assert.Equal(4, GwNodeDto.Built);
            Assert.Same(dto.Links[0].Links[0], dto.Links[1].Links[0]);
        }

        public static IEnumerable<object[]> ListDoors() =>
            new[] { Door.CoreUntyped, Door.CoreList, Door.CoreTypedList, Door.FactoryUntyped, Door.FactoryList }.Select(door => new object[] { door });

        [Theory]
        [MemberData(nameof(ListDoors))]
        public void ItemsThatShareAnOwnerAllPointAtOneCopyOfIt(Door door)
        {
            var owner = Orders(1_000);
            var factory = Preserving();
            GwItemDto.Built = 0;
            GwOwnerDto.Built = 0;

            List<GwItemDto> items = door switch
            {
                Door.CoreUntyped => Mapper.MapTo<List<GwItemDto>>((object)owner.Items)!,
                Door.CoreList => ((IEnumerable)owner.Items).MapTo<GwItemDto>().ToList(),
                Door.CoreTypedList => owner.Items.MapTo<GwItem, GwItemDto>(),
                Door.FactoryUntyped => factory.MapTo<List<GwItemDto>>((object)owner.Items)!,
                _ => factory.MapTo<GwItemDto>((IEnumerable)owner.Items).ToList(),
            };

            Assert.Equal(1_000, GwItemDto.Built);
            Assert.Equal(1, GwOwnerDto.Built);
            Assert.Equal(0, items.Count(item => item.Owner is null));
            var copy = items[0].Owner!;
            Assert.All(items, item => Assert.Same(copy, item.Owner));
            for (var i = 0; i < items.Count; i++) Assert.Same(items[i], copy.Items[i]);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.CoreTyped)]
        [InlineData(Door.FactoryUntyped)]
        public void AReferenceBackToTheRootGetsTheRootBeingFilled(Door door)
        {
            var owner = Orders(1_000);
            GwItemDto.Built = 0;
            GwOwnerDto.Built = 0;

            var dto = door switch
            {
                Door.CoreUntyped => Mapper.MapTo<GwOwnerDto>(owner)!,
                Door.CoreTyped => owner.MapTo<GwOwner, GwOwnerDto>()!,
                _ => Preserving().MapTo<GwOwnerDto>(owner)!,
            };

            Assert.Equal(1, GwOwnerDto.Built);
            Assert.Equal(1_000, GwItemDto.Built);
            Assert.All(dto.Items, item => Assert.Same(dto, item.Owner));
        }

        [Theory]
        [MemberData(nameof(SharedDoors), MemberType = typeof(GraphWorkBoundTests))]
        public void TheRootsOfOneCallShareTheirCopies(Door door)
        {
            var root = Complete(9);
            GwNodeDto.Built = 0;

            var dtos = Through(door, new[] { root, root, root }, null, Preserving());

            Assert.Equal(9, GwNodeDto.Built);
            Assert.Same(dtos[0], dtos[1]);
            Assert.Same(dtos[0], dtos[2]);
        }

        [Theory]
        [InlineData(Door.CoreUntyped)]
        [InlineData(Door.FactoryUntyped)]
        public void EachCallHasCopiesOfItsOwn(Door door)
        {
            var root = Complete(9);
            var factory = Preserving();
            GwNodeDto.Built = 0;

            var first = Through(door, new[] { root }, null, factory)[0];
            var second = Through(door, new[] { root }, null, factory)[0];

            Assert.NotSame(first, second);
            Assert.Equal(18, GwNodeDto.Built);
        }

        public class PrOtherDto
        {
            public static int Built;
            public PrOtherDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<PrOtherDto> Links { get; set; } = new();
        }

        public class PrMixedDto { public GwNodeDto? A { get; set; } public PrOtherDto? B { get; set; } }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoDestinationTypesGetACopyEach(bool factory)
        {
            var node = Complete(3);
            GwNodeDto.Built = 0;
            PrOtherDto.Built = 0;
            var pair = new GwPair { A = node, B = node };

            var dto = factory ? Preserving().Map(pair, new PrMixedDto()) : pair.Map(new PrMixedDto());

            Assert.Equal(3, GwNodeDto.Built);
            Assert.Equal(3, PrOtherDto.Built);
            Assert.Equal("n0", dto.A!.Name);
            Assert.Equal("n0", dto.B!.Name);
        }

        /// <summary>A root holding 1,000 nodes that all hold the same list of 1,000 nodes.</summary>
        private static GwNode SharedList()
        {
            var shared = Enumerable.Range(0, 1_000).Select(i => new GwNode { Name = "item" + i }).ToList();
            var root = new GwNode { Name = "root" };
            for (var i = 0; i < 1_000; i++) root.Links.Add(new GwNode { Name = "holder" + i, Links = shared });
            return root;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NodesThatShareOneSourceListShareOneDestinationList(bool factory)
        {
            var root = SharedList();
            GwNodeDto.Built = 0;

            var dto = factory ? Preserving().MapTo<GwNodeDto>(root)! : Mapper.MapTo<GwNodeDto>(root)!;

            Assert.Equal(2_001, GwNodeDto.Built);
            Assert.Single(dto.Links.Select(holder => holder.Links).Distinct(ReferenceEqualityComparer.Instance));
            Assert.Equal(1_000, dto.Links[0].Links.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WithoutSharingListsTheCountOfWorkStopsTheCall(bool factory)
        {
            // Rebuilt for each holder, the list is 1,000 x 1,000 objects. The elements each list
            // visits are counted, so the call stops long before that.
            var root = SharedList();
            Mapper.SharesCollections = false;
            Mapper.ClearCache();
            try
            {
                GwNodeDto.Built = 0;

                Stopped(() => WithLimit(100_000, () => factory ? Preserving(100_000).MapTo<GwNodeDto>(root) : Mapper.MapTo<GwNodeDto>(root)));

                Assert.InRange(GwNodeDto.Built, 1_001, 100_000);
            }
            finally
            {
                Mapper.SharesCollections = true;
                Mapper.ClearCache();
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OrdinaryGraphsStayFarUnderTheLimit(bool factory)
        {
            // Copies, references to copies and list elements are all counted: measured 5,001 for
            // the orders and at most 300,000 for the list.
            var owner = Orders(1_000);
            var flat = Enumerable.Range(0, 100_000).Select(i => new GwNode { Name = "f" + i }).ToList();

            var items = WithLimit(10_000, () => factory
                ? Preserving(10_000).MapTo<GwItemDto>((IEnumerable)owner.Items).ToList()
                : ((IEnumerable)owner.Items).MapTo<GwItemDto>().ToList());
            var nodes = WithLimit(400_000, () => factory
                ? Preserving(400_000).MapTo<GwNodeDto>((IEnumerable)flat).ToList()
                : ((IEnumerable)flat).MapTo<GwNodeDto>().ToList());

            Assert.Equal(1_000, items.Count);
            Assert.Equal(100_000, nodes.Count);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MoreDistinctObjectsThanTheLimitStopAtItAndTheNextMapWorks(bool factory)
        {
            var mapper = Preserving(20_000);
            PrTreeDto.Built = 0;

            Stopped(() => WithLimit(20_000, () => factory ? mapper.MapTo<PrTreeDto>(Tree(30_000)) : Mapper.MapTo<PrTreeDto>(Tree(30_000))));

            Assert.Equal(20_000, PrTreeDto.Built);

            GwNodeDto.Built = 0;
            var dto = WithLimit(20_000, () => factory ? Preserving(20_000).MapTo<GwNodeDto>(Complete(9)) : Mapper.MapTo<GwNodeDto>(Complete(9)))!;
            Assert.Equal(9, GwNodeDto.Built);
            Assert.Equal((9, 0), Walk(dto));
        }

        [Fact]
        public void ParallelBranchesShareOneCopyPerInstanceAndItIsWholeWhenTheCallReturns()
        {
            // Branches that reach an instance another branch is filling share its object, which may
            // still be being filled while they run. The graph is complete when the call returns.
            var factory = Preserving();
            var first = Complete(9);
            var nodes = new[] { first }.Concat(first.Links).ToArray();
            var mapped = new GwNodeDto?[nodes.Length];
            var hook = new GwHook { Run = () => Parallel.For(0, nodes.Length, i => mapped[i] = factory.MapTo<GwNodeDto>(nodes[i])) };
            GwNodeDto.Built = 0;

            factory.MapTo<GwHookDto>(hook);

            Assert.Equal(9, GwNodeDto.Built);
            Assert.Equal(9, mapped.Distinct(ReferenceEqualityComparer.Instance).Count());
            for (var i = 0; i < nodes.Length; i++)
            {
                Assert.Equal(nodes[i].Name, mapped[i]!.Name);
                Assert.Equal((9, 0), Walk(mapped[i]!));
                Assert.All(mapped[i]!.Links, link => Assert.Contains(link, mapped));
            }
        }

        /// <summary>A node whose last member throws the first time it is read.</summary>
        public class PrFuse
        {
            public string Name { get; set; } = "";
            public PrFuse? Child { get; set; }
            public PrFuse? Parent { get; set; }
            [IgnoreMap] public bool Armed { get; set; }

            public string Lit
            {
                get
                {
                    if (!Armed) return "lit";
                    Armed = false;
                    throw new InvalidOperationException("fuse");
                }
            }
        }

        public class PrFuseDto
        {
            public string Name { get; set; } = "";
            public PrFuseDto? Child { get; set; }
            public PrFuseDto? Parent { get; set; }
            public string? Lit { get; set; }
        }

        /// <summary>Maps the top of the fuse and swallows what it throws, then hands out the child.</summary>
        public class PrFuseHook
        {
            [IgnoreMap] public Func<PrFuse, object?>? Map { get; set; }
            [IgnoreMap] public PrFuse? Top { get; set; }

            public PrFuse? Node
            {
                get
                {
                    try { Map!(Top!); }
                    catch (InvalidOperationException) { }

                    return Top!.Child;
                }
            }
        }

        public class PrFuseHookDto { public PrFuseDto? Node { get; set; } }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMapThatThrowsLeavesNoHalfFilledObjectReachable(bool factory)
        {
            // The top is registered, its child is filled with a reference back to it, and then the
            // top throws. A getter swallows that, and the same call maps the child again: it must
            // not get the child that leads to the half-filled top.
            var top = new PrFuse { Name = "top", Armed = true };
            top.Child = new PrFuse { Name = "child", Parent = top };
            var mapper = Preserving();
            var hook = new PrFuseHook
            {
                Top = top,
                Map = source => factory ? mapper.MapTo<PrFuseDto>(source) : Mapper.MapTo<PrFuseDto>(source),
            };

            var dto = factory ? mapper.MapTo<PrFuseHookDto>(hook)! : Mapper.MapTo<PrFuseHookDto>(hook)!;

            Assert.False(top.Armed);
            var child = dto.Node!;
            Assert.Equal("lit", child.Lit);
            Assert.Equal("top", child.Parent!.Name);
            Assert.Equal("lit", child.Parent.Lit);
            Assert.Same(child, child.Parent.Child);
        }

        public class PrRecOwner { public string Name { get; set; } = ""; public List<PrRecItem> Items { get; set; } = new(); }

        public class PrRecItem { public string Name { get; set; } = ""; public PrRecOwner? Owner { get; set; } }

        public sealed class PrCtorOwnerDto
        {
            public PrCtorOwnerDto(string name, List<PrCtorItemDto> items) { Name = name; Items = items; }
            public string Name { get; }
            public List<PrCtorItemDto> Items { get; }
        }

        public sealed class PrCtorItemDto
        {
            public PrCtorItemDto(string name, PrCtorOwnerDto? owner) { Name = name; Owner = owner; }
            public string Name { get; }
            public PrCtorOwnerDto? Owner { get; }
        }

        private static PrRecOwner TwoItems()
        {
            var owner = new PrRecOwner { Name = "o" };
            owner.Items.Add(new PrRecItem { Name = "a", Owner = owner });
            owner.Items.Add(new PrRecItem { Name = "b", Owner = owner });
            return owner;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AReferenceReachedWhileBuildingConstructorArgumentsStaysNullAndIsNotReused(bool factory)
        {
            // The owner does not exist until its items are built, so their reference back is null.
            var owner = TwoItems();
            var mapper = Preserving();

            var dto = factory ? mapper.MapTo<PrCtorOwnerDto>(owner)! : Mapper.MapTo<PrCtorOwnerDto>(owner)!;
            Assert.All(dto.Items, item => Assert.Null(item.Owner));

            // Mapped as a list, the list built is the copy of the list passed in, so the owner
            // built for the first item holds it, and the second item gets that owner.
            var items = factory ? mapper.MapTo<PrCtorItemDto>((IEnumerable)owner.Items) : ((IEnumerable)owner.Items).MapTo<PrCtorItemDto>();
            Assert.Same(items, items[0].Owner!.Items);
            Assert.Same(items[0].Owner, items[1].Owner);
        }

        public class PrSetterOwnerDto
        {
            public PrSetterOwnerDto(string name) { Name = name; }
            public string Name { get; }
            public List<PrSetterItemDto> Items { get; set; } = new();
        }

        public class PrSetterItemDto { public string Name { get; set; } = ""; public PrSetterOwnerDto? Owner { get; set; } }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MembersSetAfterTheConstructorGetTheCopy(bool factory)
        {
            var dto = factory ? Preserving().MapTo<PrSetterOwnerDto>(TwoItems())! : Mapper.MapTo<PrSetterOwnerDto>(TwoItems())!;

            Assert.Equal(2, dto.Items.Count);
            Assert.All(dto.Items, item => Assert.Same(dto, item.Owner));
        }

        public class PrPeer { public string Name { get; set; } = ""; public PrPeer? Other { get; set; } }

        /// <summary>A record: value equality over its members, so a cycle of them hashes forever.</summary>
        public record PrPeerDto
        {
            public string Name { get; init; } = "";
            public PrPeerDto? Other { get; init; }
        }

        public class PrPeerSet { public List<PrPeer> Peers { get; set; } = new(); }

        public class PrPeerSetDto { public HashSet<PrPeerDto>? Peers { get; set; } }

        public class PrPeerKeys { public Dictionary<PrPeer, int> Peers { get; set; } = new(); }

        public class PrPeerKeysDto { public Dictionary<PrPeerDto, int>? Peers { get; set; } }

        private static (PrPeer A, PrPeer B) TwoPeers()
        {
            var a = new PrPeer { Name = "a" };
            var b = new PrPeer { Name = "b", Other = a };
            a.Other = b;
            return (a, b);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATypeWithValueEqualityIsNeverSharedSoASetOfItCanBeBuilt(bool factory)
        {
            // Shared, a and b would hold each other, and the set would hash them until the stack
            // ran out, which kills the process. A record maps as with the setting off instead.
            var (a, b) = TwoPeers();
            var source = new PrPeerSet { Peers = { a, b } };

            var dto = factory ? Preserving().MapTo<PrPeerSetDto>(source)! : Mapper.MapTo<PrPeerSetDto>(source)!;

            Assert.Equal(2, dto.Peers!.Count);
            var mappedA = dto.Peers.Single(peer => peer.Name == "a");
            Assert.Equal("b", mappedA.Other!.Name);
            Assert.Null(mappedA.Other.Other);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATypeWithValueEqualityIsNeverSharedSoItCanBeADictionaryKey(bool factory)
        {
            var (a, b) = TwoPeers();
            var source = new PrPeerKeys { Peers = { [a] = 1, [b] = 2 } };

            var dto = factory ? Preserving().MapTo<PrPeerKeysDto>(source)! : Mapper.MapTo<PrPeerKeysDto>(source)!;

            Assert.Equal(2, dto.Peers!.Count);
            var mappedA = dto.Peers.Keys.Single(peer => peer.Name == "a");
            Assert.Equal(1, dto.Peers[mappedA]);
            Assert.Null(mappedA.Other!.Other);
        }

        /// <summary>Turns the setting off while the call that read it is still running.</summary>
        public class PrFlip
        {
            [IgnoreMap] public GwNode? Graph { get; set; }

            public GwNode? Node
            {
                get
                {
                    Mapper.PreserveReferences = false;
                    return Graph;
                }
            }
        }

        public class PrFlipDto { public GwNodeDto? Node { get; set; } }

        [Fact]
        public void TheSettingIsReadOnceWhenTheCallStarts()
        {
            GwNodeDto.Built = 0;

            var dto = Mapper.MapTo<PrFlipDto>(new PrFlip { Graph = Complete(9) })!;

            Assert.Equal(9, GwNodeDto.Built);
            Assert.Equal((9, 0), Walk(dto.Node!));

            // The next call reads it off.
            GwNodeDto.Built = 0;
            Assert.NotNull(Mapper.MapTo<GwNodeDto>(Complete(9)));
            Assert.Equal(NineNodeCopies, GwNodeDto.Built);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static (WeakReference Source, WeakReference Copy) MapAndLetGo(bool factory)
        {
            var root = Complete(9);
            var dto = factory ? Preserving().MapTo<GwNodeDto>(root) : Mapper.MapTo<GwNodeDto>(root);
            return (new WeakReference(root), new WeakReference(dto));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NoCopyIsHeldAfterTheCall(bool factory)
        {
            var (source, copy) = MapAndLetGo(factory);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(source.IsAlive);
            Assert.False(copy.IsAlive);
        }

        [Fact]
        public void TheFactoryLimitMessageSaysReferencesCount()
        {
            var stopped = Stopped(() => Preserving(50).MapTo<GwNodeDto>(Complete(12)));
            Assert.Contains("reference to an object already built", stopped.Message);
        }

        public class PrRoot
        {
            public string Name { get; set; } = "r";
            public PrRoot? Back { get; set; }
        }

        public class PrRootDto
        {
            public string Name { get; set; } = "";
            public PrRootDto? Back { get; set; }
        }

        public class PrRootDerivedDto : PrRootDto
        {
        }

        [Fact]
        public void ADerivedDestinationHandedInIsWhatABackReferenceOfTheDeclaredTypeGets()
        {
            var source = new PrRoot();
            source.Back = source;

            var given = new PrRootDerivedDto();
            Assert.Same(given, Mapper.Map<PrRootDto>(source, given).Back);

            var handed = new PrRootDerivedDto();
            Assert.Same(handed, Preserving().Map<PrRootDto>(source, handed).Back);
        }

        public class PrWaitNode
        {
            public PrWaitNode? Next { get; set; }
        }

        public class PrWaitNodeDto
        {
            public static Action<int>? OnBuilt;
            public static int Built;

            public PrWaitNodeDto() => OnBuilt?.Invoke(Interlocked.Increment(ref Built));

            public PrWaitNodeDto? Next { get; set; }
        }

        [Fact]
        public void AConstructorWaitingOnAMapOfItsOwnSourceIsNotLeftWaiting()
        {
            var factory = Preserving();
            var a = new PrWaitNode();
            var b = new PrWaitNode { Next = a };
            a.Next = b;

            // The second object built is b's. Its constructor waits for a task that maps b again
            // under the same call, as a reference back to an instance still being constructed.
            var returned = true;
            PrWaitNodeDto.Built = 0;
            PrWaitNodeDto.OnBuilt = n =>
            {
                if (n == 2) returned = Task.Run(() => factory.MapTo<PrWaitNodeDto>(b)).Wait(TimeSpan.FromSeconds(30));
            };
            try
            {
                var mapped = factory.MapTo<PrWaitNodeDto>(a)!;
                Assert.True(returned);
                Assert.Same(mapped, mapped.Next!.Next);
            }
            finally
            {
                PrWaitNodeDto.OnBuilt = null;
            }
        }
    }
}
