using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// The cycle check against each way into the core and the factory. Each test is one hazard
    /// and runs through every door, because each door keeps its own path state and a fix to one
    /// has left the others behind before.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class CycleCheckDoorTests
    {
        public enum Door
        {
            CoreUntyped,
            CoreTyped,
            CoreOnto,
            CoreList,
            CoreTypedList,
            FactoryUntyped,
            FactoryList,
            FactoryOnto,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        private static TDest? Through<TSource, TDest>(Door door, TSource source, IMapperInstance factory)
            where TSource : class
            where TDest : class, new()
        {
            switch (door)
            {
                case Door.CoreUntyped: return Mapper.MapTo<TDest>(source);
                case Door.CoreTyped: return source.MapTo<TSource, TDest>();
                case Door.CoreOnto: return source.Map(new TDest());
                case Door.CoreList: return ((IEnumerable)new List<TSource> { source }).MapTo<TDest>()[0];
                case Door.CoreTypedList: return new List<TSource> { source }.MapTo<TSource, TDest>()[0];
                case Door.FactoryUntyped: return factory.MapTo<TDest>(source);
                case Door.FactoryList: return factory.MapTo<TDest>((IEnumerable)new List<TSource> { source })[0];
                case Door.FactoryOnto: return factory.Map(source, new TDest());
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        private static bool Finishes(Action action)
        {
            var worker = new Thread(() => action()) { IsBackground = true };
            worker.Start();
            return worker.Join(TimeSpan.FromSeconds(10));
        }

        // ---- The same source into a second destination type --------------------------------------

        public class MxNode { public string Name { get; set; } = ""; public MxNode? Next { get; set; } }
        public class MxOuterDto { public string Name { get; set; } = ""; public MxLeafDto? Next { get; set; } }
        public class MxLeafDto { public string Name { get; set; } = ""; }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ASourceMapsIntoASecondDestinationTypeOnItsOwnPath(Door door)
        {
            // The node is its own Next, but the member it lands in is a different type, so this is
            // a second map of the node, not a repeat of the first.
            var node = new MxNode { Name = "n" };
            node.Next = node;

            var dto = Through<MxNode, MxOuterDto>(door, node, MapperFactory.Create());

            Assert.Equal("n", dto!.Next?.Name);
        }

        // ---- Sibling tasks -----------------------------------------------------------------------

        public class MxGate
        {
            [IgnoreMap] public Barrier? Barrier { get; set; }
            private string _name = "";
            public string Name
            {
                get
                {
                    Barrier?.SignalAndWait(TimeSpan.FromSeconds(5));
                    return _name;
                }
                set => _name = value;
            }
            public MxGate? Next { get; set; }
        }

        public class MxGateDto { public string Name { get; set; } = ""; public MxGateDto? Next { get; set; } }

        public class MxSpawner
        {
            [IgnoreMap] public Func<MxGate, MxGateDto?>? MapChild { get; set; }
            [IgnoreMap] public MxGate? Child { get; set; }
            public string Name { get; set; } = "";
            public MxSpawner? Next { get; set; }

            public string? Pair
            {
                get
                {
                    if (MapChild is null || Child is null) return null;

                    // Both tasks are inside the child at once: each waits at the barrier for the other.
                    Child.Barrier = new Barrier(2);
                    var first = Task.Run(() => MapChild(Child));
                    var second = Task.Run(() => MapChild(Child));
                    Task.WaitAll(first, second);
                    return $"{first.Result?.Name}/{second.Result?.Name}";
                }
            }
        }

        public class MxSpawnerDto { public string Name { get; set; } = ""; public string? Pair { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void SiblingTasksBothMapTheSameChild(Door door)
        {
            // A child that one task is mapping is not on the path of its sibling.
            var factory = MapperFactory.Create();
            var spawner = new MxSpawner { Name = "p", Child = new MxGate { Name = "c" } };
            spawner.MapChild = child => Through<MxGate, MxGateDto>(door, child, factory);

            var dto = Through<MxSpawner, MxSpawnerDto>(door, spawner, factory);

            Assert.Equal("c/c", dto!.Pair);
        }

        // ---- A throwing hook or logger -------------------------------------------------------------

        public class MxFragile
        {
            [IgnoreMap] public bool Fail { get; set; }
            public string Name { get; set; } = "";
            public MxFragile? Next { get; set; }

            public string? Probe
            {
                get
                {
                    if (!Fail) return null;
                    Fail = false;
                    throw new InvalidOperationException("stop");
                }
            }
        }

        public class MxFragileDto { public string Name { get; set; } = ""; public MxFragileDto? Next { get; set; } public string? Probe { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AMapThatThrowsLeavesNothingOnThePath(Door door)
        {
            var factory = MapperFactory.Create();
            var child = new MxFragile { Name = "b", Fail = true };
            var root = new MxFragile { Name = "a", Next = child };

            Assert.ThrowsAny<Exception>(() => Through<MxFragile, MxFragileDto>(door, root, factory));
            var dto = Through<MxFragile, MxFragileDto>(door, root, factory);

            Assert.Equal("a", dto!.Name);
            Assert.Equal("b", dto.Next?.Name);
        }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ALoggerThatThrowsOnARepeatLeavesNothingOnThePath(Door door)
        {
            var throwOnce = true;
            void Log(string message)
            {
                if (!throwOnce) return;
                throwOnce = false;
                throw new InvalidOperationException(message);
            }

            var factory = MapperFactory.Create(new MapperOptions { Logger = Log });
            var node = new MxNode { Name = "n" };
            node.Next = node;

            var saved = Mapper.Logger;
            Mapper.Logger = Log;
            try
            {
                Assert.ThrowsAny<Exception>(() => Through<MxNode, MxNodeDto>(door, node, factory));
                var dto = Through<MxNode, MxNodeDto>(door, node, factory);

                Assert.Equal("n", dto!.Name);
            }
            finally
            {
                Mapper.Logger = saved;
            }
        }

        public class MxNodeDto { public string Name { get; set; } = ""; public MxNodeDto? Next { get; set; } }

        public class MxSecondDto { public string Name { get; set; } = ""; public MxSecondDto? Next { get; set; } }

        public class MxTwoWay
        {
            // A field: a delegate property can hold anything, so the type would be checked from the first level.
            public Func<MxTwoWay, MxSecondDto?>? MapSecond;
            public string Name { get; set; } = "";
            public MxTwoWay? Next { get; set; }

            // Past MaxDepth, maps itself into a second type. A throwing logger fails the first
            // try, and the retry is a map that never started, so nothing should refuse it.
            public string? Second
            {
                get
                {
                    if (MapSecond is null) return null;
                    try
                    {
                        return MapSecond(this)?.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        return MapSecond(this)?.Name ?? "refused";
                    }
                }
            }
        }

        public class MxTwoWayDto { public string Name { get; set; } = ""; public string? Second { get; set; } }
        public class MxTwoWayHolder { public MxTwoWay? Inner { get; set; } }
        public class MxTwoWayHolderDto { public MxTwoWayDto? Inner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void PastMaxDepthASourceMapsIntoASecondTypeEvenWhenTheLoggerThrows(Door door)
        {
            var thrown = false;
            void Log(string message)
            {
                if (thrown) return;
                thrown = true;
                throw new InvalidOperationException(message);
            }

            var factory = MapperFactory.Create(new MapperOptions { MaxDepth = 1, Logger = Log });
            var inner = new MxTwoWay { Name = "s" };
            inner.MapSecond = self => Through<MxTwoWay, MxSecondDto>(door, self, factory);

            var savedDepth = Mapper.MaxDepth;
            var savedLogger = Mapper.Logger;
            Mapper.MaxDepth = 1;
            Mapper.Logger = Log;
            try
            {
                var dto = Through<MxTwoWayHolder, MxTwoWayHolderDto>(door, new MxTwoWayHolder { Inner = inner }, factory);

                Assert.Equal("s", dto!.Inner?.Second);
            }
            finally
            {
                Mapper.MaxDepth = savedDepth;
                Mapper.Logger = savedLogger;
            }
        }

        // ---- Generic and derived classes -----------------------------------------------------------

        public class MxPet<T> { public string Name { get; set; } = ""; }
        public class MxDog<T> : MxPet<T> { public MxOwner<T>? Owner { get; set; } }
        public class MxOwner<T> { public string Name { get; set; } = ""; public List<MxPet<T>> Pets { get; set; } = new(); }

        public class MxPlainPet { public string Name { get; set; } = ""; }
        public class MxPlainDog : MxPlainPet { public MxPlainOwner? Owner { get; set; } }
        public class MxPlainOwner { public string Name { get; set; } = ""; public List<MxPlainPet> Pets { get; set; } = new(); }

        public class MxOwnerDto
        {
            public static int Built;
            public MxOwnerDto() { Built++; }
            public string Name { get; set; } = "";
            public List<MxPetDto> Pets { get; set; } = new();
        }

        public class MxPetDto { public string Name { get; set; } = ""; public MxOwnerDto? Owner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AGenericDerivedClassThatPointsBackCostsWhatAPlainOneDoes(Door door)
        {
            // The plain owner is the control: its cycle closes through a derived class the check
            // already sees. The generic one closes the same way, through Dog<int> : Pet<int>, and
            // built about n factorial owners for n dogs when the check missed it.
            var plain = new MxPlainOwner { Name = "o" };
            var generic = new MxOwner<int> { Name = "o" };
            for (var i = 0; i < 6; i++)
            {
                plain.Pets.Add(new MxPlainDog { Name = "d" + i, Owner = plain });
                generic.Pets.Add(new MxDog<int> { Name = "d" + i, Owner = generic });
            }

            MxOwnerDto.Built = 0;
            Through<MxPlainOwner, MxOwnerDto>(door, plain, MapperFactory.Create());
            var plainBuilt = MxOwnerDto.Built;

            MxOwnerDto.Built = 0;
            var dto = Through<MxOwner<int>, MxOwnerDto>(door, generic, MapperFactory.Create());

            Assert.Equal(6, dto!.Pets.Count);
            Assert.Equal(plainBuilt, MxOwnerDto.Built);
        }

        // ---- Collection types that hold themselves -------------------------------------------------

        public class MxA : IEnumerable<MxB>
        {
            public IEnumerator<MxB> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class MxB : IEnumerable<MxA>
        {
            public IEnumerator<MxA> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class MxPairHolder { public string Name { get; set; } = ""; public MxA? Item { get; set; } }
        public class MxPairHolderDto { public string Name { get; set; } = ""; public MxA? Item { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void TwoCollectionTypesThatHoldEachOtherDoNotHang(Door door)
        {
            // The member is null. Planning the map is what hung, walking A, B, A, B for good.
            MxPairHolderDto? dto = null;

            Assert.True(Finishes(() => dto = Through<MxPairHolder, MxPairHolderDto>(door, new MxPairHolder { Name = "h" }, MapperFactory.Create())));
            Assert.Equal("h", dto!.Name);
        }

        public class MxBag : List<MxBag> { }
        public class MxBagHolder { public string Name { get; set; } = ""; public MxBag? Bag { get; set; } }
        public class MxBagHolderDto { public string Name { get; set; } = ""; public List<MxBagHolderDto>? Bag { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ACollectionThatHoldsItselfEnds(Door door)
        {
            var bag = new MxBag();
            bag.Add(bag);
            MxBagHolderDto? dto = null;

            Assert.True(Finishes(() => dto = Through<MxBagHolder, MxBagHolderDto>(door, new MxBagHolder { Name = "h", Bag = bag }, MapperFactory.Create())));
            Assert.Equal("h", dto!.Name);
        }

        // ---- MaxDepth past the first-repeat rule ---------------------------------------------------

        public class MxEcho
        {
            // A field: a delegate property can hold anything, so the type would be checked from the first level.
            public Func<MxEcho, MxEchoDto?>? Again;
            [IgnoreMap] public int Reads { get; set; }
            public string Name { get; set; } = "";

            // Maps itself again into the same type. The type holds no member of its own type, so
            // its instances are checked only past MaxDepth, and that is where this ends.
            public string? Echo
            {
                get
                {
                    Reads++;
                    return Again?.Invoke(this)?.Name;
                }
            }
        }

        public class MxEchoDto { public string Name { get; set; } = ""; public string? Echo { get; set; } }

        [Fact]
        public void TheFactoryStopsARepeatAtTheMaxDepthItWasGiven()
        {
            int ReadsWith(MapperOptions options)
            {
                var factory = MapperFactory.Create(options);
                var echo = new MxEcho { Name = "e" };
                echo.Again = self => factory.MapTo<MxEchoDto>(self);
                factory.MapTo<MxEchoDto>(echo);
                return echo.Reads;
            }

            var low = ReadsWith(new MapperOptions { MaxDepth = 2 });
            var standard = ReadsWith(new MapperOptions());

            Assert.Equal(3, low);
            Assert.Equal(33, standard);
        }
    }
}
