using AutoMapper.Features;
using AutoMapper.Internal.Mappers;

namespace AutoMapper;

/// <summary>Settings and maps shared by a <see cref="Profile"/> and the configuration as a whole.</summary>
public interface IProfileExpression
{
    /// <summary>Stops matching constructor parameters to source members.</summary>
    void DisableConstructorMapping();

    /// <summary>Adds a map from <typeparamref name="TSource"/> to <typeparamref name="TDestination"/>.</summary>
    IMappingExpression<TSource, TDestination> CreateMap<TSource, TDestination>();

    /// <summary>Adds a map, naming the side validation checks.</summary>
    IMappingExpression<TSource, TDestination> CreateMap<TSource, TDestination>(MemberList memberList);

    /// <summary>Adds a map for ProjectTo only.</summary>
    IProjectionExpression<TSource, TDestination> CreateProjection<TSource, TDestination>();

    /// <summary>Adds a map for ProjectTo only, naming the side validation checks.</summary>
    IProjectionExpression<TSource, TDestination> CreateProjection<TSource, TDestination>(MemberList memberList);

    /// <summary>Adds a map between types known at run time, which can be open generics.</summary>
    IMappingExpression CreateMap(Type sourceType, Type destinationType);

    /// <summary>Adds a map between types known at run time, naming the side validation checks.</summary>
    IMappingExpression CreateMap(Type sourceType, Type destinationType, MemberList memberList);

    /// <summary>Forgets the recognised source prefixes, including the default "Get".</summary>
    void ClearPrefixes();

    /// <summary>Source member prefixes to ignore while matching.</summary>
    void RecognizePrefixes(params string[] prefixes);

    /// <summary>Source member postfixes to ignore while matching.</summary>
    void RecognizePostfixes(params string[] postfixes);

    /// <summary>Replaces text in member names while matching.</summary>
    void ReplaceMemberName(string original, string newValue);

    /// <summary>Destination member prefixes to ignore while matching.</summary>
    void RecognizeDestinationPrefixes(params string[] prefixes);

    /// <summary>Destination member postfixes to ignore while matching.</summary>
    void RecognizeDestinationPostfixes(params string[] postfixes);

    /// <summary>Ignores destination members whose name starts with this text.</summary>
    void AddGlobalIgnore(string propertyNameStartingWith);

    /// <summary>Whether a null source object gives a null destination. True unless set.</summary>
    bool? AllowNullDestinationValues { get; set; }

    /// <summary>Whether a null source collection gives null rather than an empty collection. False unless set.</summary>
    bool? AllowNullCollections { get; set; }

    /// <summary>How source member names are split into words.</summary>
    INamingConvention SourceMemberNamingConvention { get; set; }

    /// <summary>How destination member names are split into words.</summary>
    INamingConvention DestinationMemberNamingConvention { get; set; }

    /// <summary>Which properties are mapped. Public ones unless set.</summary>
    Func<PropertyInfo, bool> ShouldMapProperty { get; set; }

    /// <summary>Which fields are mapped. Public ones unless set.</summary>
    Func<FieldInfo, bool> ShouldMapField { get; set; }

    /// <summary>Which parameterless source methods are read. Every ordinary one unless set.</summary>
    Func<MethodInfo, bool> ShouldMapMethod { get; set; }

    /// <summary>Which destination constructors can be used. All of them, private ones included, unless set.</summary>
    Func<ConstructorInfo, bool> ShouldUseConstructor { get; set; }

    string ProfileName { get; }

    /// <summary>Lets the single parameter extension methods of a static class act as source members.</summary>
    void IncludeSourceExtensionMethods(Type type);

    /// <summary>Changes applied to every mapped value of a type.</summary>
    List<ValueTransformerConfiguration> ValueTransformers { get; }

    /// <summary>Whether ProjectTo guards every member access against null, for providers that run in memory.</summary>
    bool? EnableNullPropagationForQueryMapping { get; set; }

    /// <summary>Runs for every map, after its own configuration.</summary>
    void ForAllMaps(Action<TypeMap, IMappingExpression> configuration);

    /// <summary>Runs for every mapped property that meets the condition.</summary>
    void ForAllPropertyMaps(Func<PropertyMap, bool> condition, Action<PropertyMap, IMemberConfigurationExpression> memberOptions);

    /// <summary>Another name for <see cref="ReplaceMemberName"/>.</summary>
    void RecognizeAlias(string original, string alias);
}

/// <summary>Which members validation checks.</summary>
public enum MemberList
{
    /// <summary>Every destination member must be mapped.</summary>
    Destination = 0,

    /// <summary>Every source member must be used.</summary>
    Source = 1,

    /// <summary>Nothing is checked.</summary>
    None = 2,
}

/// <summary>The configuration of a mapper: profiles, maps and settings.</summary>
public interface IMapperConfigurationExpression : IProfileExpression
{
    /// <summary>Adds a profile.</summary>
    void AddProfile(Profile profile);

    /// <summary>Creates and adds a profile.</summary>
    void AddProfile<TProfile>() where TProfile : Profile, new();

    /// <summary>Creates and adds a profile.</summary>
    void AddProfile(Type profileType);

    /// <summary>Adds several profiles.</summary>
    void AddProfiles(IEnumerable<Profile> enumerableOfProfiles);

    /// <summary>Adds the profiles and <see cref="AutoMapAttribute"/> classes found in the assemblies.</summary>
    void AddMaps(IEnumerable<Assembly> assembliesToScan);

    /// <inheritdoc cref="AddMaps(IEnumerable{Assembly})"/>
    void AddMaps(params Assembly[] assembliesToScan);

    /// <inheritdoc cref="AddMaps(IEnumerable{Assembly})"/>
    void AddMaps(IEnumerable<string> assemblyNamesToScan);

    /// <inheritdoc cref="AddMaps(IEnumerable{Assembly})"/>
    void AddMaps(params string[] assemblyNamesToScan);

    /// <summary>Adds the profiles and <see cref="AutoMapAttribute"/> classes found in the assemblies of these types.</summary>
    void AddMaps(IEnumerable<Type> typesFromAssembliesContainingMappingDefinitions);

    /// <inheritdoc cref="AddMaps(IEnumerable{Type})"/>
    void AddMaps(params Type[] typesFromAssembliesContainingMappingDefinitions);

    /// <summary>How resolvers, converters and mapping actions are created.</summary>
    void ConstructServicesUsing(Func<Type, object> constructor);

    /// <summary>Adds a profile written in place.</summary>
    void CreateProfile(string profileName, Action<IProfileExpression> config);

    /// <summary>The conversions tried for a pair with no map, in order.</summary>
    List<IObjectMapper> Mappers { get; }

    /// <summary>Extensions set on this configuration.</summary>
    Features<IGlobalFeature> Features { get; }

    /// <summary>Settings few configurations need.</summary>
    IGlobalConfigurationExpression Advanced { get; }
}
