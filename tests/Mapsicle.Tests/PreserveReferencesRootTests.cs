using System.Collections;
using System.Collections.Generic;
using System.Linq;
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

        // The README and the changelog name this gap. Closing it means changing both.
        [Fact]
        public void AnArrayOrSetReachedFromItsOwnItemIsNullThereInTheStaticMapper()
        {
            var array = Mapper.MapTo<PrFamilyArrayDto>(Siblings())!;
            var set = Mapper.MapTo<PrFamilySetDto>(Siblings())!;

            Assert.Equal(2, array.Others!.Length);
            Assert.Null(array.Others[0].Others);
            Assert.Equal(2, set.Others!.Count);
            Assert.Null(set.Others.Single(child => child.Name == "first").Others);
        }

        [Fact]
        public void AnArrayOrSetReachedFromItsOwnItemIsAnotherOneInAFactoryMapper()
        {
            var array = Preserving().MapTo<PrFamilyArrayDto>(Siblings())!;
            var set = Preserving().MapTo<PrFamilySetDto>(Siblings())!;

            Assert.Equal(2, array.Others![0].Others!.Length);
            Assert.NotSame(array.Others, array.Others[0].Others);

            var inner = set.Others!.Single(child => child.Name == "first").Others!;
            Assert.Equal(2, inner.Count);
            Assert.NotSame(set.Others, inner);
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
