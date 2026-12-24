using System;
using System.Collections.Generic;
using AutoMapper;

namespace App
{
    // Between them these maps use every rule that faults.py breaks and OrderProfile does not.
    public class City { public string Name { get; set; } }
    public class Address { public City City { get; set; } }
    public class Person { public int Id { get; set; } public Address Address { get; set; } public string Alias { get; set; } public int Age { get; set; } public decimal Price { get; set; } }
    public class PersonDto { public int Id { get; set; } public string AddressCityName { get; set; } public string Nick { get; set; } public int Age { get; set; } public string Price { get; set; } public int Seen { get; set; } }

    public class Pet { public string Name { get; set; } }
    public class Dog : Pet { public int Tricks { get; set; } }
    public class PetDto { public string Label { get; set; } }
    public class DogDto : PetDto { public int Tricks { get; set; } }

    public class CoveredProfile : Profile
    {
        public CoveredProfile()
        {
            CreateMap<Person, PersonDto>()
                .ForMember(d => d.Id, o => o.PreCondition(s => s.Id < 0))
                .ForMember(d => d.Age, o => o.Condition((source, destination, value) => value < 0))
                .ForMember(d => d.Nick, o => o.MapFrom(s => s.Alias))
                .ForMember(d => d.Price, o => o.ConvertUsing(new InEuro(), s => s.Price))
                .ForMember(d => d.Seen, o => o.Ignore())
                .AfterMap((source, destination) => destination.Seen = 7)
                .ReverseMap();
            CreateMap<City, string>().ConvertUsing<CityName>();
            CreateMap<Pet, PetDto>().ForMember(d => d.Label, o => o.MapFrom(s => s.Name + "!")).Include<Dog, DogDto>();
            CreateMap<Dog, DogDto>();
        }
    }

    public class InEuro : IValueConverter<decimal, string> { public string Convert(decimal source, ResolutionContext context) => source + " EUR"; }
    public class CityName : ITypeConverter<City, string> { public string Convert(City source, string destination, ResolutionContext context) => "city of " + source?.Name; }
}
