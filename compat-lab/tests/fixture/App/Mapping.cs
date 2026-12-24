using AutoMapper;

namespace App
{
    public class Source { public string Name { get; set; } }
    public class Target { public string Name { get; set; } }

    public static class Mapping
    {
#warning a warning that the project turns into an error
        public static Target Map(Source source) =>
            new MapperConfiguration(c => c.CreateMap<Source, Target>()).CreateMapper().Map<Target>(source);
    }
}
