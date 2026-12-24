using AutoMapper;

var mapper = new MapperConfiguration(cfg =>
    cfg.CreateMap<Person, PersonDto>()
        .ForMember(d => d.FullName, o => o.MapFrom(s => s.First + " " + s.Last))
        .ForMember(d => d.Age, o => o.MapFrom(s => 2026 - s.BirthYear))
        .ForMember(d => d.Email, o => { o.PreCondition(s => s.ShareEmail); o.MapFrom(s => s.Email); })
        .ForMember(d => d.Notes, o => o.Ignore())
        .ReverseMap()
        .ForPath(s => s.First, o => o.MapFrom(d => d.FullName.Split(' ', 2)[0])))
    .CreateMapper();

var ada = new Person { First = "Ada", Last = "Lovelace", BirthYear = 1990, Email = "ada@example.com" };
var dto = mapper.Map<PersonDto>(ada);
Console.WriteLine($"{dto.FullName}, {dto.Age}, email: {dto.Email ?? "not shared"}, notes: {dto.Notes ?? "none"}");

var back = mapper.Map<Person>(dto);
Console.WriteLine($"Back again: {back.First}");

class Person
{
    public string First { get; set; }
    public string Last { get; set; }
    public int BirthYear { get; set; }
    public string Email { get; set; }
    public bool ShareEmail { get; set; }
}

class PersonDto
{
    public string FullName { get; set; }
    public int Age { get; set; }
    public string Email { get; set; }
    public string Notes { get; set; }
}
