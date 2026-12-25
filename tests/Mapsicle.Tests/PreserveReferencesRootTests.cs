using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using static Mapsicle.Tests.GraphWorkBoundTests;
using static Mapsicle.Tests.PreserveReferencesTests;

namespace Mapsicle.Tests
{
    /// <summary>
    /// With <see cref="Mapper.PreserveReferences"/> on, what a door is handed or builds first is
    /// the copy of its source for the whole call, as every object under it is.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class PreserveReferencesRootTests : System.IDisposable
    {
        private readonly bool _saved = Mapper.PreserveReferences;

        public PreserveReferencesRootTests() => Mapper.PreserveReferences = true;

        public void Dispose() => Mapper.PreserveReferences = _saved;

        public class PrAnimal { public string Name { get; set; } = ""; public PrPetOwner? Boss { get; set; } }

        public class PrDog : PrAnimal { public string Tricks { get; set; } = ""; }

        public class PrPetOwner { public string Name { get; set; } = ""; public List<PrAnimal> Pets { get; set; } = new(); }

        public class PrAnimalDto { public string Name { get; set; } = ""; public PrPetOwnerDto? Boss { get; set; } }

        public class PrPetOwnerDto { public string Name { get; set; } = ""; public List<PrAnimalDto> Pets { get; set; } = new(); }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheDestinationAMapOntoIsHandedIsTheCopyOfTheSource(bool factory)
        {
            var self = new GwNode { Name = "self" };
            self.Links.Add(self);
            var a = new GwNode { Name = "a" };
            var b = new GwNode { Name = "b", Links = { a } };
            a.Links.Add(b);

            var selfDto = new GwNodeDto();
            var aDto = new GwNodeDto();
            if (factory)
            {
                var mapper = Preserving();
                mapper.Map(self, selfDto);
                mapper.Map(a, aDto);
            }
            else
            {
                self.Map(selfDto);
                a.Map(aDto);
            }

            Assert.Same(selfDto, selfDto.Links[0]);
            Assert.Same(aDto, aDto.Links[0].Links[0]);
        }

        [Theory]
        [InlineData(Door.CoreList)]
        [InlineData(Door.CoreTypedList)]
        [InlineData(Door.FactoryList)]
        public void TheListADoorBuildsIsTheCopyOfTheListItWasHanded(Door door)
        {
            var owner = Orders(3);

            var items = door switch
            {
                Door.CoreList => ((IEnumerable)owner.Items).MapTo<GwItemDto>(),
                Door.CoreTypedList => owner.Items.MapTo<GwItem, GwItemDto>(),
                _ => Preserving().MapTo<GwItemDto>((IEnumerable)owner.Items),
            };

            Assert.Same(items, items[0].Owner!.Items);
            Assert.Same(items[2], items[0].Owner!.Items[2]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AListReachedTwiceAsTheItemOfAnotherIsOneList(bool factory)
        {
            var shared = new List<GwNode> { new GwNode { Name = "n" } };
            var source = new GwNested { Groups = { shared, shared } };

            var dto = factory ? Preserving().MapTo<GwNestedDto>(source)! : Mapper.MapTo<GwNestedDto>(source)!;

            Assert.Same(dto.Groups[0], dto.Groups[1]);
        }

        [Fact]
        public void ATypedMapOfADerivedInstanceIsWhatAReferenceBackToItGets()
        {
            var owner = new PrPetOwner { Name = "o" };
            var dog = new PrDog { Name = "d", Boss = owner, Tricks = "sit" };
            owner.Pets.Add(dog);

            var typed = dog.MapTo<PrAnimal, PrAnimalDto>()!;
            var untyped = Mapper.MapTo<PrAnimalDto>(dog)!;

            Assert.Same(typed, typed.Boss!.Pets[0]);
            Assert.Same(untyped, untyped.Boss!.Pets[0]);
        }

        public class PrFamily { public string Name { get; set; } = ""; public List<PrFamily> Others { get; set; } = new(); }

        public class PrFamilyArrayDto { public string Name { get; set; } = ""; public PrFamilyArrayDto[]? Others { get; set; } }

        public class PrFamilySetDto { public string Name { get; set; } = ""; public HashSet<PrFamilySetDto>? Others { get; set; } }

        public class PrFamilyListDto { public string Name { get; set; } = ""; public IList<PrFamilyListDto>? Others { get; set; } }

        /// <summary>A parent whose first child holds the list both children are in.</summary>
        private static PrFamily Siblings()
        {
            var children = new List<PrFamily>();
            children.Add(new PrFamily { Name = "first", Others = children });
            children.Add(new PrFamily { Name = "second" });
            return new PrFamily { Name = "parent", Others = children };
        }

        private static T Shared<T>(bool factory, object source) =>
            factory ? Preserving().MapTo<T>(source)! : Mapper.MapTo<T>(source)!;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnArrayOrSetReachedFromItsOwnItemIsThatOne(bool factory)
        {
            var array = Shared<PrFamilyArrayDto>(factory, Siblings());
            var set = Shared<PrFamilySetDto>(factory, Siblings());

            Assert.Equal(new[] { "first", "second" }, array.Others!.Select(child => child.Name));
            Assert.Same(array.Others, array.Others![0].Others);
            Assert.Equal(2, set.Others!.Count);
            Assert.Same(set.Others, set.Others.Single(child => child.Name == "first").Others);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnArrayOrSetHandedToTheDoorIsWhatItsOwnItemHolds(bool factory)
        {
            var children = Siblings().Others;

            var array = Shared<PrFamilyArrayDto[]>(factory, children);
            var set = Shared<HashSet<PrFamilySetDto>>(factory, children);

            Assert.Same(array, array[0].Others);
            Assert.Same(set, set.Single(child => child.Name == "first").Others);
        }

        public class PrTribe { public string Name { get; set; } = ""; public IEnumerable<PrTribe>? Others { get; set; } }

        public class PrTribeArrayDto { public string Name { get; set; } = ""; public PrTribeArrayDto[]? Others { get; set; } }

        public class PrTribeSetDto { public string Name { get; set; } = ""; public HashSet<PrTribeSetDto>? Others { get; set; } }

        private sealed class PrLazy : IEnumerable<PrTribe>
        {
            private readonly List<PrTribe> _items = new();

            public void Add(PrTribe item) => _items.Add(item);

            public IEnumerator<PrTribe> GetEnumerator() => _items.GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASourceSetTellsItsCountWithoutTheOldInterface(bool factory)
        {
            var others = new HashSet<PrTribe>();
            others.Add(new PrTribe { Name = "first", Others = others });

            var dto = Shared<PrTribeArrayDto>(factory, new PrTribe { Others = others });

            Assert.Same(dto.Others, dto.Others!.Single().Others);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASourceWithNoCountStillMakesASharedSetButNotASharedArray(bool factory)
        {
            var others = new PrLazy();
            others.Add(new PrTribe { Name = "first", Others = others });
            var root = new PrTribe { Others = others };

            var set = Shared<PrTribeSetDto>(factory, root);
            var array = Shared<PrTribeArrayDto>(factory, root);

            Assert.Same(set.Others, set.Others!.Single().Others);
            Assert.Equal("first", array.Others!.Single().Name);
            Assert.NotSame(array.Others, array.Others!.Single().Others);
        }

        /// <summary>Says it holds more items than it does, or fewer, or throws when asked.</summary>
        private sealed class PrMiscounted : IReadOnlyCollection<PrTribe>
        {
            private readonly List<PrTribe> _items = new();
            private readonly int _off;

            public PrMiscounted(int off) => _off = off;

            public int Count => _off == int.MaxValue ? throw new System.NotSupportedException() : _items.Count + _off;

            public void Add(PrTribe item) => _items.Add(item);

            public IEnumerator<PrTribe> GetEnumerator() => _items.GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        [Theory]
        [InlineData(false, 1)]
        [InlineData(false, -1)]
        [InlineData(false, 2_000_000_000)]
        [InlineData(false, int.MaxValue)]
        [InlineData(true, 1)]
        [InlineData(true, -1)]
        [InlineData(true, 2_000_000_000)]
        [InlineData(true, int.MaxValue)]
        public void ACountThatMayBeWrongNeverSizesAnArray(bool factory, int off)
        {
            var others = new PrMiscounted(off);
            others.Add(new PrTribe { Name = "first", Others = others });
            others.Add(new PrTribe { Name = "second" });

            var dto = Shared<PrTribeArrayDto>(factory, new PrTribe { Others = others });

            Assert.Equal(new[] { "first", "second" }, dto.Others!.Select(child => child.Name));
            var inner = dto.Others![0].Others;
            if (factory) Assert.Equal(new[] { "first", "second" }, inner!.Select(child => child.Name));
            else Assert.Null(inner);
        }

        public class PrShrinking
        {
            internal System.Action? OnRead;

            public string Name { get; set; } = "";

            public string Read { get { OnRead?.Invoke(); return ""; } }

            public IEnumerable<PrShrinking>? Others { get; set; }

            public IEnumerable<PrShrinking>? Again { get; set; }
        }

        public class PrShrinkingDto
        {
            public string Name { get; set; } = "";

            public string Read { get; set; } = "";

            public PrShrinkingDto[]? Others { get; set; }

            public PrShrinkingDto[]? Again { get; set; }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnArrayWhoseSourceShrankWhileItWasMappedIsNotHandedToALaterReference(bool factory)
        {
            var last = new PrShrinking { Name = "last" };
            var others = new HashSet<PrShrinking>();
            others.Add(new PrShrinking { Name = "first", OnRead = () => others.Remove(last) });
            others.Add(new PrShrinking { Name = "second" });
            others.Add(last);

            var dto = Shared<PrShrinkingDto>(factory, new PrShrinking { Others = others, Again = others });

            Assert.Equal(new[] { "first", "second" }, dto.Others!.Select(child => child?.Name));
            Assert.Equal(new[] { "first", "second" }, dto.Again!.Select(child => child?.Name));
        }

        [Fact]
        public void ParallelBranchesShareOneArrayAndOneSetPerSourceList()
        {
            const int Lists = 500, Branches = 4;
            var factory = Preserving();
            var lists = Enumerable.Range(0, Lists).Select(_ => Siblings().Others).ToArray();
            var arrays = new PrFamilyArrayDto[Lists, Branches][];
            var sets = new HashSet<PrFamilySetDto>[Lists, Branches];
            var hook = new GwHook
            {
                Run = () =>
                {
                    using var together = new Barrier(Branches);
                    var branches = Enumerable.Range(0, Branches).Select(branch => Task.Factory.StartNew(() =>
                    {
                        for (var i = 0; i < Lists; i++)
                        {
                            if (!together.SignalAndWait(System.TimeSpan.FromSeconds(30))) return;
                            arrays[i, branch] = factory.MapTo<PrFamilyArrayDto[]>((object)lists[i])!;
                            if (!together.SignalAndWait(System.TimeSpan.FromSeconds(30))) return;
                            sets[i, branch] = factory.MapTo<HashSet<PrFamilySetDto>>((object)lists[i])!;
                        }
                    }, TaskCreationOptions.LongRunning)).ToArray();
                    Assert.True(Task.WaitAll(branches, System.TimeSpan.FromSeconds(60)));
                },
            };

            factory.MapTo<GwHookDto>(hook);

            for (var i = 0; i < Lists; i++)
            {
                Assert.Equal(new[] { "first", "second" }, arrays[i, 0].Select(child => child.Name));
                Assert.Equal(2, sets[i, 0].Count);
                for (var branch = 1; branch < Branches; branch++)
                {
                    Assert.Same(arrays[i, 0], arrays[i, branch]);
                    Assert.Same(sets[i, 0], sets[i, branch]);
                }
            }
        }

        /// <summary>Hashes its members, so a cycle of these would never finish being hashed.</summary>
        public class PrHashedDto
        {
            public string Name { get; set; } = "";

            public HashSet<PrHashedDto>? Others { get; set; }

            public override bool Equals(object? obj) => obj is PrHashedDto other && other.Name == Name;

            public override int GetHashCode() =>
                (Name?.GetHashCode() ?? 0) ^ (Others?.Sum(other => (other?.GetHashCode() ?? 0) & 0xFF) ?? 0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASetOfItemsWithTheirOwnEqualityIsNeverPutInsideItself(bool factory)
        {
            var dto = Shared<PrHashedDto>(factory, Siblings());

            Assert.Equal(2, dto.Others!.Count);
            Assert.NotSame(dto.Others, dto.Others.Single(child => child.Name == "first").Others);
        }

        public class PrHashedArrayDto
        {
            public string Name { get; set; } = "";

            public PrHashedArrayDto[]? Others { get; set; }

            public override bool Equals(object? obj) => obj is PrHashedArrayDto other && other.Name == Name;

            public override int GetHashCode() =>
                (Name?.GetHashCode() ?? 0) ^ (Others?.Sum(other => (other?.GetHashCode() ?? 0) & 0xFF) ?? 0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnArrayOfItemsWithTheirOwnEqualityIsNeverPutInsideItself(bool factory)
        {
            var dto = Shared<PrHashedArrayDto>(factory, Siblings());

            Assert.Equal(new[] { "first", "second" }, dto.Others!.Select(child => child.Name));
            Assert.NotSame(dto.Others, dto.Others![0].Others);
            Assert.Equal(dto.GetHashCode(), dto.GetHashCode());
        }

        public class PrThrower
        {
            public string Name { get; set; } = "";

            public bool Throws { get; set; }

            public string Fails => Throws ? throw new System.InvalidOperationException("no") : "";

            public List<PrThrower> Others { get; set; } = new();

            public List<PrThrower> Again { get; set; } = new();
        }

        public class PrThrowerDto
        {
            public string Name { get; set; } = "";

            public string Fails { get; set; } = "";

            public HashSet<PrThrowerDto>? Others { get; set; }

            public HashSet<PrThrowerDto>? Again { get; set; }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ASetThatFailedIsNotHandedToALaterReference(bool factory)
        {
            var bad = new List<PrThrower> { new() { Name = "good" }, new() { Name = "bad", Throws = true } };

            var dto = Shared<PrThrowerDto>(factory, new PrThrower { Others = bad, Again = bad });

            Assert.Null(dto.Others);
            Assert.Null(dto.Again);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AListReachedFromItsOwnItemIsThatList(bool factory)
        {
            var dto = factory ? Preserving().MapTo<PrFamilyListDto>(Siblings())! : Mapper.MapTo<PrFamilyListDto>(Siblings())!;

            Assert.Equal(2, dto.Others!.Count);
            Assert.Same(dto.Others, dto.Others[0].Others);
        }

        public class PrGetter
        {
            [IgnoreMap] public GwOwner? Owner { get; set; }

            public List<GwItemDto> Items => ((IEnumerable)Owner!.Items).MapTo<GwItemDto>();
        }

        public class PrGetterDto { public List<GwItemDto>? Items { get; set; } }

        [Fact]
        public void AListASourceGetterMapsIsAListOfItsOwn()
        {
            var dto = Mapper.MapTo<PrGetterDto>(new PrGetter { Owner = Orders(2) })!;

            Assert.Equal(2, dto.Items!.Count);
            Assert.Equal(2, dto.Items[0].Owner!.Items.Count);
            Assert.NotSame(dto.Items, dto.Items[0].Owner!.Items);
        }
    }
}
