using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// The cycle check against each way into the fluent mapper. The core's suite of the same name
    /// covers the core and the factory, and the logger case, which needs the static logger.
    /// </summary>
    public class CycleCheckDoorTests
    {
        public enum Door
        {
            Map,
            MapTyped,
            MapOnto,
        }

        public static IEnumerable<object[]> Doors() =>
            Enum.GetValues(typeof(Door)).Cast<Door>().Select(door => new object[] { door });

        private static TDest? Through<TSource, TDest>(Door door, IMapper mapper, TSource source)
            where TSource : class
            where TDest : class, new()
        {
            switch (door)
            {
                case Door.Map: return mapper.Map<TDest>(source);
                case Door.MapTyped: return mapper.Map<TSource, TDest>(source);
                case Door.MapOnto: return mapper.Map(source, new TDest());
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        /// <summary>
        /// Runs both on threads of their own, so both run at once however busy the thread pool is.
        /// With Task.Run, a busy pool on Windows CI left both tasks queued, Task.WaitAll ran them
        /// inline one after the other, and each waited out the barrier alone.
        /// </summary>
        internal static (T First, T Second) OnTwoThreads<T>(Func<T> first, Func<T> second)
        {
            T a = default!, b = default!;
            Exception? failure = null;
            var one = new Thread(() => { try { a = first(); } catch (Exception ex) { failure = ex; } });
            var two = new Thread(() => { try { b = second(); } catch (Exception ex) { failure = ex; } });
            one.Start();
            two.Start();
            one.Join();
            two.Join();
            if (failure != null) throw new InvalidOperationException("A map on one of the two threads threw.", failure);
            return (a, b);
        }

        private static bool Finishes(Action action)
        {
            var worker = new Thread(() => action()) { IsBackground = true };
            worker.Start();
            return worker.Join(TimeSpan.FromSeconds(10));
        }

        public class FxNode { public string Name { get; set; } = ""; public FxNode? Next { get; set; } }
        public class FxOuterDto { public string Name { get; set; } = ""; public FxLeafDto? Next { get; set; } }
        public class FxLeafDto { public string Name { get; set; } = ""; }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ASourceMapsIntoASecondDestinationTypeOnItsOwnPath(Door door)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FxNode, FxOuterDto>();
                c.CreateMap<FxNode, FxLeafDto>();
            }).CreateMapper();
            var node = new FxNode { Name = "n" };
            node.Next = node;

            var dto = Through<FxNode, FxOuterDto>(door, mapper, node);

            Assert.Equal("n", dto!.Next?.Name);
        }

        public class FxGate
        {
            [IgnoreMap] public Barrier? Barrier { get; set; }
            private string _name = "";
            public string Name
            {
                get
                {
                    // Each map runs on a thread of its own, so the other always arrives. The
                    // timeout only ends the test if a map never gets here.
                    if (Barrier != null && !Barrier.SignalAndWait(TimeSpan.FromSeconds(60)))
                    {
                        throw new TimeoutException("The two child maps were not inside the child at the same time.");
                    }

                    return _name;
                }
                set => _name = value;
            }
            public FxGate? Next { get; set; }
        }

        public class FxGateDto { public string Name { get; set; } = ""; public FxGateDto? Next { get; set; } }

        public class FxSpawner
        {
            [IgnoreMap] public Func<FxGate, FxGateDto?>? MapChild { get; set; }
            [IgnoreMap] public FxGate? Child { get; set; }
            public string Name { get; set; } = "";
            public FxSpawner? Next { get; set; }

            public string? Pair
            {
                get
                {
                    if (MapChild is null || Child is null) return null;

                    Child.Barrier = new Barrier(2);
                    var (first, second) = OnTwoThreads(() => MapChild(Child), () => MapChild(Child));
                    return $"{first?.Name}/{second?.Name}";
                }
            }
        }

        public class FxSpawnerDto { public string Name { get; set; } = ""; public string? Pair { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void SiblingTasksBothMapTheSameChild(Door door)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FxSpawner, FxSpawnerDto>();
                c.CreateMap<FxGate, FxGateDto>();
            }).CreateMapper();
            var spawner = new FxSpawner { Name = "p", Child = new FxGate { Name = "c" } };
            spawner.MapChild = child => Through<FxGate, FxGateDto>(door, mapper, child);

            var dto = Through<FxSpawner, FxSpawnerDto>(door, mapper, spawner);

            Assert.Equal("c/c", dto!.Pair);
        }

        public class FxFragile
        {
            [IgnoreMap] public bool Fail { get; set; }
            public string Name { get; set; } = "";
            public FxFragile? Next { get; set; }
        }

        public class FxFragileDto { public string Name { get; set; } = ""; public FxFragileDto? Next { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AHookThatThrowsLeavesNothingOnThePath(Door door)
        {
            var mapper = new MapperConfiguration(c =>
                c.CreateMap<FxFragile, FxFragileDto>().BeforeMap((s, d) =>
                {
                    if (!s.Fail) return;
                    s.Fail = false;
                    throw new InvalidOperationException("stop");
                })).CreateMapper();
            var root = new FxFragile { Name = "a", Next = new FxFragile { Name = "b", Fail = true } };

            Assert.ThrowsAny<Exception>(() => Through<FxFragile, FxFragileDto>(door, mapper, root));
            var dto = Through<FxFragile, FxFragileDto>(door, mapper, root);

            Assert.Equal("a", dto!.Name);
            Assert.Equal("b", dto.Next?.Name);
        }

        public class FxPet<T> { public string Name { get; set; } = ""; }
        public class FxDog<T> : FxPet<T> { public FxOwner<T>? Owner { get; set; } }
        public class FxOwner<T> { public string Name { get; set; } = ""; public List<FxPet<T>> Pets { get; set; } = new(); }

        public class FxPlainPet { public string Name { get; set; } = ""; }
        public class FxPlainDog : FxPlainPet { public FxPlainOwner? Owner { get; set; } }
        public class FxPlainOwner { public string Name { get; set; } = ""; public List<FxPlainPet> Pets { get; set; } = new(); }

        public class FxOwnerDto
        {
            public static int Built;
            public FxOwnerDto() { Built++; }
            public string Name { get; set; } = "";
            public List<FxPetDto> Pets { get; set; } = new();
        }

        public class FxPetDto { public string Name { get; set; } = ""; public FxOwnerDto? Owner { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void AGenericDerivedClassThatPointsBackCostsWhatAPlainOneDoes(Door door)
        {
            var mapper = new MapperConfiguration(c =>
            {
                c.CreateMap<FxPlainOwner, FxOwnerDto>();
                c.CreateMap<FxOwner<int>, FxOwnerDto>();
            }).CreateMapper();
            var plain = new FxPlainOwner { Name = "o" };
            var generic = new FxOwner<int> { Name = "o" };
            for (var i = 0; i < 6; i++)
            {
                plain.Pets.Add(new FxPlainDog { Name = "d" + i, Owner = plain });
                generic.Pets.Add(new FxDog<int> { Name = "d" + i, Owner = generic });
            }

            FxOwnerDto.Built = 0;
            Through<FxPlainOwner, FxOwnerDto>(door, mapper, plain);
            var plainBuilt = FxOwnerDto.Built;

            FxOwnerDto.Built = 0;
            var dto = Through<FxOwner<int>, FxOwnerDto>(door, mapper, generic);

            Assert.Equal(6, dto!.Pets.Count);
            Assert.Equal(plainBuilt, FxOwnerDto.Built);
        }

        public class FxA : IEnumerable<FxB>
        {
            public IEnumerator<FxB> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class FxB : IEnumerable<FxA>
        {
            public IEnumerator<FxA> GetEnumerator() { yield break; }
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public class FxPairHolder { public string Name { get; set; } = ""; public FxA? Item { get; set; } }
        public class FxPairHolderDto { public string Name { get; set; } = ""; public FxA? Item { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void TwoCollectionTypesThatHoldEachOtherDoNotHang(Door door)
        {
            FxPairHolderDto? dto = null;

            Assert.True(Finishes(() =>
            {
                var mapper = new MapperConfiguration(c => c.CreateMap<FxPairHolder, FxPairHolderDto>()).CreateMapper();
                dto = Through<FxPairHolder, FxPairHolderDto>(door, mapper, new FxPairHolder { Name = "h" });
            }));
            Assert.Equal("h", dto!.Name);
        }

        public class FxBag : List<FxBag> { }
        public class FxBagHolder { public string Name { get; set; } = ""; public FxBag? Bag { get; set; } }
        public class FxBagHolderDto { public string Name { get; set; } = ""; public List<FxBagHolderDto>? Bag { get; set; } }

        [Theory]
        [MemberData(nameof(Doors))]
        public void ACollectionThatHoldsItselfEnds(Door door)
        {
            var bag = new FxBag();
            bag.Add(bag);
            FxBagHolderDto? dto = null;

            Assert.True(Finishes(() =>
            {
                var mapper = new MapperConfiguration(c => c.CreateMap<FxBagHolder, FxBagHolderDto>()).CreateMapper();
                dto = Through<FxBagHolder, FxBagHolderDto>(door, mapper, new FxBagHolder { Name = "h", Bag = bag });
            }));
            Assert.Equal("h", dto!.Name);
        }
    }
}
