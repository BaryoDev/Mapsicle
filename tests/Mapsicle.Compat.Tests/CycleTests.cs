using AutoMapper;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>Objects that refer back to each other, with and without the configuration knowing.</summary>
public class CycleTests
{
    public class Person
    {
        public string? Name { get; set; }
        public Person? Friend { get; set; }
    }

    public class PersonDto
    {
        public string? Name { get; set; }
        public PersonDto? Friend { get; set; }
    }

    public class Parent
    {
        public List<Child> Children { get; set; } = [];
    }

    public class Child
    {
        public Parent? Parent { get; set; }
    }

    public class ParentDto
    {
        public List<ChildDto> Children { get; set; } = [];
    }

    public class ChildDto
    {
        public ParentDto? Parent { get; set; }
    }

    [Fact]
    public void ACycleTheTypesShowIsPreservedWithoutConfiguration()
    {
        var person = new Person { Name = "Ada" };
        person.Friend = new Person { Name = "Grace", Friend = person };
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Person, PersonDto>()).CreateMapper();

        var mapped = OnStack.Run(OnStack.Small, () => mapper.Map<PersonDto>(person));

        Assert.Equal("Ada", mapped.Name);
        Assert.Equal("Grace", mapped.Friend!.Name);
        Assert.Same(mapped, mapped.Friend.Friend);
    }

    [Fact]
    public void ACycleThroughACollectionIsPreserved()
    {
        var parent = new Parent();
        parent.Children.Add(new() { Parent = parent });
        parent.Children.Add(new() { Parent = parent });
        var mapper = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Parent, ParentDto>();
            cfg.CreateMap<Child, ChildDto>();
        }).CreateMapper();

        var mapped = mapper.Map<ParentDto>(parent);

        Assert.Equal(2, mapped.Children.Count);
        Assert.All(mapped.Children, child => Assert.Same(mapped, child.Parent));
    }

    [Theory]
    [InlineData(OnStack.Small)]
    [InlineData(OnStack.Default)]
    [InlineData(64 * 1024 * 1024)]
    public void ACycleOnlyAFunctionFollowsIsRefusedBeforeTheStackRunsOut(int stack)
    {
        var person = new Person { Name = "Ada" };
        person.Friend = person;
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Person, PersonDto>()
            .ConvertUsing((source, _, context) => new() { Name = source.Name, Friend = context.Mapper.Map<PersonDto>(source.Friend) })).CreateMapper();

        var error = Assert.Throws<MappingTooDeepException>(() => OnStack.Run(stack, () => mapper.Map<PersonDto>(person)));

        Assert.Contains("PreserveReferences", error.Message);
        Assert.Equal("Ada", mapper.Map<PersonDto>(new Person { Name = "Ada" }).Name);
    }

    [Fact]
    public void ACycleOnAnExistingDestinationEnds()
    {
        var person = new Person { Name = "Ada" };
        person.Friend = person;
        var existing = new PersonDto();
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Person, PersonDto>()).CreateMapper();

        OnStack.Run(OnStack.Small, () => mapper.Map(person, existing));

        Assert.Same(existing, existing.Friend);
    }

    [Fact]
    public void ATypeThatContainsItselfCanBeValidatedAndCompiled()
    {
        var configuration = new MapperConfiguration(cfg =>
        {
            cfg.CreateMap<Person, PersonDto>();
            cfg.CreateMap<Parent, ParentDto>();
            cfg.CreateMap<Child, ChildDto>();
        });

        configuration.AssertConfigurationIsValid();
        OnStack.Run(OnStack.Small, () =>
        {
            configuration.CompileMappings();
            return true;
        });
    }
}
