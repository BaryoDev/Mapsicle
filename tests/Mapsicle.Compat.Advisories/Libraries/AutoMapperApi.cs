using Setup = AutoMapper.IMapperConfigurationExpression;

namespace Mapsicle.Compat.Advisories;

/// <summary>Every library that keeps AutoMapper's API, including the drop-in.</summary>
public static class Library
{
    static MapperConfiguration Configuration(Action<Setup> configure) => new(configure);

    static Func<Func<object, object>> With<TSource, TDest>(Action<Setup> configure) => () =>
    {
        var mapper = Configuration(configure).CreateMapper();
        return source => mapper.Map<TSource, TDest>((TSource)source);
    };

    static Func<Func<object, object>> ByRuntimeType<TDest>(Action<Setup> configure) => () =>
    {
        var mapper = Configuration(configure).CreateMapper();
        return source => mapper.Map<TDest>(source);
    };

    public static Dictionary<string, Func<Func<object, object>>> For(int levels) => new()
    {
        ["CVE-2026-32933"] = ByRuntimeType<Circular>(cfg => cfg.CreateMap<Circular, Circular>()),
        ["CVE-2026-128082"] = ByRuntimeType<CircularClass>(cfg => cfg.CreateMap<CircularClass, CircularClass>().MaxDepth(10)),
        ["CVE-2026-128082-construct-using"] = With<Node, NodeDto>(cfg => cfg.CreateMap<Node, NodeDto>()
            .ConstructUsing((s, context) => new NodeDto { Next = s.Next == null ? null : context.Mapper.Map<NodeDto>(s.Next) })
            .ForMember(d => d.Next, o => o.Ignore())),
        ["CVE-2026-128081-derived-maps"] = With<Animal, AnimalDto>(cfg =>
        {
            cfg.CreateMap<Animal, AnimalDto>().MaxDepth(10).Include<Dog, DogDto>();
            cfg.CreateMap<Dog, DogDto>();
        }),
        ["CVE-2026-128081-object-member"] = With<ObjectNode, NodeDto>(cfg => cfg.CreateMap<ObjectNode, NodeDto>()),
        ["CVE-2026-128081-interface-member"] = With<InterfaceNode, NodeDto>(cfg => cfg.CreateMap<InterfaceNode, NodeDto>()),
        ["CVE-2026-128081-dictionary-source"] = ByRuntimeType<NodeDto>(_ => { }),
        ["CVE-2026-128081-dynamic-source"] = ByRuntimeType<NodeDto>(_ => { }),
        ["CVE-2026-128081-type-converter"] = With<Node, NodeDto>(cfg => cfg.CreateMap<Node, NodeDto>().ConvertUsing(new RecursiveConverter())),
        ["property"] = With<Node, NodeDto>(cfg => cfg.CreateMap<Node, NodeDto>()),
        ["constructor-class"] = With<Node, NodeClass>(cfg => cfg.CreateMap<Node, NodeClass>()),
        ["constructor-record"] = With<Node, NodeRecord>(cfg => cfg.CreateMap<Node, NodeRecord>()),
        ["derived-maps"] = With<Animal, AnimalDto>(cfg =>
        {
            cfg.CreateMap<Animal, AnimalDto>().Include<Dog, DogDto>();
            cfg.CreateMap<Dog, DogDto>();
        }),
        ["collection"] = With<Branch, BranchDto>(cfg => cfg.CreateMap<Branch, BranchDto>()),
        ["dictionary-member"] = With<Keyed, KeyedDto>(cfg => cfg.CreateMap<Keyed, KeyedDto>()),
        ["onto-existing"] = () =>
        {
            var mapper = Configuration(cfg => cfg.CreateMap<Node, NodeDto>()).CreateMapper();
            var existing = Cases.ExistingNodeDto(levels);
            return source =>
            {
                var result = mapper.Map((Node)source, existing);
                return ReferenceEquals(result, existing) ? result : throw new InvalidOperationException("mapped onto another object");
            };
        },
        ["value-resolver"] = With<Node, NodeDto>(cfg => cfg.CreateMap<Node, NodeDto>()
            .ForMember(d => d.Next, o => o.MapFrom(new RecursiveResolver()))),
        ["cycle"] = With<Node, NodeDto>(cfg => cfg.CreateMap<Node, NodeDto>()),
        ["project-to"] = () =>
        {
            var configuration = Configuration(cfg => cfg.CreateMap<Node, NodeDto>());
            return source => ((IQueryable<Node>)source).ProjectTo<NodeDto>(configuration).Single();
        },
    };

    sealed class RecursiveConverter : ITypeConverter<Node, NodeDto>
    {
        public NodeDto Convert(Node source, NodeDto destination, ResolutionContext context) => source is null
            ? null
            : new NodeDto { Id = source.Id, Next = context.Mapper.Map<Node, NodeDto>(source.Next) };
    }

    sealed class RecursiveResolver : IValueResolver<Node, NodeDto, NodeDto>
    {
        public NodeDto Resolve(Node source, NodeDto destination, NodeDto destMember, ResolutionContext context) =>
            source.Next is null ? null : context.Mapper.Map<Node, NodeDto>(source.Next);
    }
}
