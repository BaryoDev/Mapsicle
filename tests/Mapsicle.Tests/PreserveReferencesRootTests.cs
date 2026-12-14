using System.Collections;
using System.Collections.Generic;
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
    }
}
