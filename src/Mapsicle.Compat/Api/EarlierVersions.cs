using AutoMapper.Internal.Mappers;

namespace AutoMapper
{
    /// <summary>Calls that versions 9 and 10 offered directly on the configuration and later versions moved behind Internal().</summary>
    /// <remarks>Extensions rather than interface members, so a hand written IConfigurationProvider still compiles.</remarks>
    public static class EarlierVersionExtensions
    {
        /// <summary>Every configured map.</summary>
        public static TypeMap[] GetAllTypeMaps(this IConfigurationProvider configuration) => [.. configuration.Internal().GetAllTypeMaps()];

        /// <summary>The map configured for exactly this pair, or null.</summary>
        public static TypeMap FindTypeMapFor<TSource, TDestination>(this IConfigurationProvider configuration) =>
            configuration.Internal().FindTypeMapFor<TSource, TDestination>();

        /// <inheritdoc cref="FindTypeMapFor{TSource, TDestination}(IConfigurationProvider)"/>
        public static TypeMap FindTypeMapFor(this IConfigurationProvider configuration, Type sourceType, Type destinationType) =>
            configuration.Internal().FindTypeMapFor(sourceType, destinationType);

        /// <inheritdoc cref="FindTypeMapFor{TSource, TDestination}(IConfigurationProvider)"/>
        public static TypeMap FindTypeMapFor(this IConfigurationProvider configuration, TypePair typePair) => configuration.Internal().FindTypeMapFor(typePair);

        /// <summary>The map used for this pair, which can be one for base types or a closed generic, or null.</summary>
        public static TypeMap ResolveTypeMap(this IConfigurationProvider configuration, Type sourceType, Type destinationType) =>
            configuration.Internal().ResolveTypeMap(sourceType, destinationType);

        /// <inheritdoc cref="ResolveTypeMap(IConfigurationProvider, Type, Type)"/>
        public static TypeMap ResolveTypeMap(this IConfigurationProvider configuration, TypePair typePair) => configuration.Internal().ResolveTypeMap(typePair);

        /// <summary>Creates a service the way resolvers are created for this call.</summary>
        public static T CreateInstance<T>(this IMappingOperationOptions options)
        {
            var type = typeof(T);
            return (T)(options.ServiceCtor(type) ?? throw new AutoMapperMappingException("Cannot create an instance of type " + type));
        }
    }

    /// <summary>Leaves the member alone, in every map to the type it belongs to, and out of validation.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
    public class IgnoreMapAttribute : Attribute
    {
    }
}

namespace AutoMapper.EarlierVersions
{
    /// <summary>The checks of one map or one profile that versions 9 and 10 offered directly on the configuration.</summary>
    /// <remarks>
    /// In a namespace of their own, because C# before 13 counts every method of a name when code holds one in a
    /// variable. Next to IConfigurationProvider they made `var check = provider.AssertConfigurationIsValid;`,
    /// which compiles on 11 to 14, the error CS8917.
    /// </remarks>
    public static class ConfigurationChecks
    {
        /// <summary>Checks one map.</summary>
        public static void AssertConfigurationIsValid(this IConfigurationProvider configuration, TypeMap typeMap) =>
            configuration.Internal().AssertConfigurationIsValid(typeMap);

        /// <summary>Checks the maps of one profile.</summary>
        public static void AssertConfigurationIsValid(this IConfigurationProvider configuration, string profileName) =>
            configuration.Internal().AssertConfigurationIsValid(profileName);

        /// <inheritdoc cref="AssertConfigurationIsValid(IConfigurationProvider, string)"/>
        public static void AssertConfigurationIsValid<TProfile>(this IConfigurationProvider configuration) where TProfile : Profile, new() =>
            configuration.Internal().AssertConfigurationIsValid<TProfile>();
    }
}

namespace AutoMapper.Mappers
{
    /// <summary>The conversions tried, in order, for a pair with no map.</summary>
    public static class MapperRegistry
    {
        /// <summary>A new list of the built in conversions.</summary>
        public static List<IObjectMapper> Mappers() =>
        [
            new CollectionMapper(),
            new AssignableMapper(),
            new NullableSourceMapper(),
            new ToStringMapper(),
            new NullableDestinationMapper(),
            new ConvertMapper(),
            new StringToEnumMapper(),
            new EnumToEnumMapper(),
            new ParseStringMapper(),
            new UnderlyingTypeEnumMapper(),
            new KeyValueMapper(),
            new ConstructorMapper(),
            new ConversionOperatorMapper("op_Implicit"),
            new ConversionOperatorMapper("op_Explicit"),
            new FromDynamicMapper(),
            new ToDynamicMapper(),
            new FromStringDictionaryMapper(),
            new ToStringDictionaryMapper(),
            new TypeConverterMapper(),
        ];
    }
}
