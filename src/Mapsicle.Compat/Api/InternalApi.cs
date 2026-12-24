using AutoMapper.Configuration.Conventions;
using AutoMapper.Features;
using AutoMapper.Internal.Mappers;
using AutoMapper.QueryableExtensions.Impl;

namespace AutoMapper.Internal;

/// <summary>Reaches the members meant for extensions rather than everyday use.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class InternalApi
{
    public static IGlobalConfiguration Internal(this IConfigurationProvider configuration) => (IGlobalConfiguration)configuration;
    public static IGlobalConfigurationExpression Internal(this IMapperConfigurationExpression configuration) => (IGlobalConfigurationExpression)configuration;
    public static IProfileExpressionInternal Internal(this IProfileExpression profile) => (IProfileExpressionInternal)profile;
}

[EditorBrowsable(EditorBrowsableState.Never)]
public interface IGlobalConfigurationExpression : IMapperConfigurationExpression, IProfileExpressionInternal
{
    Func<Type, object> ServiceCtor { get; }
    IReadOnlyCollection<IProfileConfiguration> Profiles { get; }

    /// <summary>Adds a check that validation runs for every map and built in mapper it visits.</summary>
    void Validator(Action<ValidationContext> validator);

    /// <summary>
    /// How many nested maps deep a member counts as inlined. Every nested map has a plan of its own
    /// here, so this only sets <see cref="MemberMap.Inline"/>.
    /// </summary>
    int MaxExecutionPlanDepth { get; set; }

    List<Action<ValidationContext>> Validators { get; }
    List<IProjectionMapper> ProjectionMappers { get; }

    /// <summary>How many times ProjectTo expands a type inside itself. Zero unless set.</summary>
    int RecursiveQueriesMaxDepth { get; set; }

    /// <summary>Whether validation accepts several CreateMap calls for one pair. The last one wins either way.</summary>
    bool AllowAdditiveTypeMapCreation { get; set; }
}

[EditorBrowsable(EditorBrowsableState.Never)]
public interface IGlobalConfiguration : IConfigurationProvider
{
    TypeMap ResolveAssociatedTypeMap(TypePair types);
    IReadOnlyCollection<TypeMap> GetAllTypeMaps();
    TypeMap FindTypeMapFor(Type sourceType, Type destinationType);
    TypeMap FindTypeMapFor(TypePair typePair);
    TypeMap FindTypeMapFor<TSource, TDestination>();
    TypeMap ResolveTypeMap(Type sourceType, Type destinationType);
    TypeMap ResolveTypeMap(TypePair typePair);
    void AssertConfigurationIsValid(TypeMap typeMap);
    void AssertConfigurationIsValid(string profileName);
    void AssertConfigurationIsValid<TProfile>() where TProfile : Profile, new();
    IEnumerable<IObjectMapper> GetMappers();
    Features<IRuntimeFeature> Features { get; }
    IObjectMapper FindMapper(TypePair types);
    IProjectionBuilder ProjectionBuilder { get; }
    Func<TSource, TDestination, ResolutionContext, TDestination> GetExecutionPlan<TSource, TDestination>(in MapRequest mapRequest);
    void RegisterTypeMap(TypeMap typeMap);
    LambdaExpression BuildExecutionPlan(in MapRequest mapRequest);
    bool EnableNullPropagationForQueryMapping { get; }
    Func<Type, object> ServiceCtor { get; }
    int MaxExecutionPlanDepth { get; }
    int RecursiveQueriesMaxDepth { get; }
    ProfileMap[] Profiles { get; }
    TypeMap GetIncludedTypeMap(TypePair typePair);
    TypeMap GetIncludedTypeMap(Type sourceType, Type destinationType);
    TypeMap[] GetIncludedTypeMaps(IReadOnlyCollection<TypePair> includedTypes);
    void RegisterAsMap(TypeMapConfiguration typeMapConfiguration);
}

[EditorBrowsable(EditorBrowsableState.Never)]
public interface IProfileExpressionInternal : IProfileExpression
{
    List<string> Prefixes { get; }
    List<string> Postfixes { get; }
    MemberConfiguration MemberConfiguration { get; }
    bool? MethodMappingEnabled { get; set; }
    bool? FieldMappingEnabled { get; set; }
}
