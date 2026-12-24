using System.Collections.Concurrent;
using AutoMapper.Configuration.Conventions;

namespace AutoMapper;

/// <summary>A profile with its settings combined with the global ones, and the maps built from it.</summary>
[DebuggerDisplay("{Name}")]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ProfileMap
{
    private readonly Dictionary<TypePair, TypeMapConfiguration> _openTypeMapConfigs = [];
    private readonly PropertyMapAction[] _allPropertyMapActions;
    private readonly Action<TypeMap, IMappingExpression>[] _allTypeMapActions;
    private readonly ConcurrentDictionary<Type, TypeDetails> _typeDetails = new();
    private TypeMapConfiguration[] _typeMapConfigs;

    public ProfileMap(IProfileConfiguration profile, IGlobalConfigurationExpression configuration = null)
    {
        var global = (IProfileConfiguration)configuration;
        var own = (IProfileExpressionInternal)profile;
        Name = profile.ProfileName;
        AllowNullCollections = profile.AllowNullCollections ?? global?.AllowNullCollections ?? false;
        AllowNullDestinationValues = profile.AllowNullDestinationValues ?? global?.AllowNullDestinationValues ?? true;
        EnableNullPropagationForQueryMapping = profile.EnableNullPropagationForQueryMapping ?? global?.EnableNullPropagationForQueryMapping ?? false;
        ConstructorMappingEnabled = profile.ConstructorMappingEnabled ?? global?.ConstructorMappingEnabled ?? true;
        MethodMappingEnabled = profile.MethodMappingEnabled ?? global?.MethodMappingEnabled ?? true;
        FieldMappingEnabled = profile.FieldMappingEnabled ?? global?.FieldMappingEnabled ?? true;
        ShouldMapField = profile.ShouldMapField ?? global?.ShouldMapField ?? (field => field.IsPublic);
        ShouldMapProperty = profile.ShouldMapProperty ?? global?.ShouldMapProperty ?? (property => property.IsPublic());
        ShouldMapMethod = profile.ShouldMapMethod ?? global?.ShouldMapMethod ?? (method => !method.IsSpecialName);
        ShouldUseConstructor = profile.ShouldUseConstructor ?? global?.ShouldUseConstructor ?? (_ => true);
        ValueTransformers = [.. profile.ValueTransformers, .. global?.ValueTransformers ?? []];
        GlobalIgnores = [.. profile.GlobalIgnores, .. global?.GlobalIgnores ?? []];
        SourceExtensionMethods = [.. profile.SourceExtensionMethods, .. global?.SourceExtensionMethods ?? []];
        _allPropertyMapActions = [.. profile.AllPropertyMapActions, .. global?.AllPropertyMapActions ?? []];
        _allTypeMapActions = [.. profile.AllTypeMapActions, .. global?.AllTypeMapActions ?? []];
        Prefixes = [.. own.Prefixes.Concat(configuration?.Prefixes ?? []).Distinct()];
        Postfixes = [.. own.Postfixes.Concat(configuration?.Postfixes ?? []).Distinct()];

        MemberConfiguration = own.MemberConfiguration;
        if (configuration == null)
        {
            MemberConfiguration.SourceNamingConvention ??= PascalCaseNamingConvention.Instance;
            MemberConfiguration.DestinationNamingConvention ??= PascalCaseNamingConvention.Instance;
        }
        else
        {
            MemberConfiguration.Merge(configuration.MemberConfiguration);
        }
        MemberConfiguration.Seal();

        _typeMapConfigs = [.. profile.TypeMapConfigs];
        TypeMapsCount = _typeMapConfigs.Length + _typeMapConfigs.Count(config => config.ReverseTypeMap != null);
        foreach (var config in profile.OpenTypeMapConfigs)
        {
            _openTypeMapConfigs.Add(config.Types, config);
            if (config.ReverseTypeMap is { } reverseMap)
            {
                _openTypeMapConfigs.Add(reverseMap.Types, reverseMap);
            }
        }
    }

    public string Name { get; }
    public int OpenTypeMapsCount => _openTypeMapConfigs.Count;
    public int TypeMapsCount { get; }
    public bool AllowNullCollections { get; }
    public bool AllowNullDestinationValues { get; }
    public bool ConstructorMappingEnabled { get; }
    public bool EnableNullPropagationForQueryMapping { get; }
    public bool MethodMappingEnabled { get; }
    public bool FieldMappingEnabled { get; }
    public Func<FieldInfo, bool> ShouldMapField { get; }
    public Func<PropertyInfo, bool> ShouldMapProperty { get; }
    public Func<MethodInfo, bool> ShouldMapMethod { get; }
    public Func<ConstructorInfo, bool> ShouldUseConstructor { get; }
    public IEnumerable<PropertyMapAction> AllPropertyMapActions => _allPropertyMapActions;
    public IEnumerable<Action<TypeMap, IMappingExpression>> AllTypeMapActions => _allTypeMapActions;
    public HashSet<string> GlobalIgnores { get; }
    public MemberConfiguration MemberConfiguration { get; }
    public IReadOnlyCollection<MethodInfo> SourceExtensionMethods { get; }
    public List<string> Prefixes { get; }
    public List<string> Postfixes { get; }
    public IReadOnlyCollection<ValueTransformerConfiguration> ValueTransformers { get; }

    public TypeDetails CreateTypeDetails(Type type) =>
        _typeDetails.TryGetValue(type, out var details) ? details : _typeDetails.GetOrAdd(type, new TypeDetails(type, this));

    public bool AllowsNullDestinationValuesFor(MemberMap memberMap = null) => memberMap?.AllowNull ?? AllowNullDestinationValues;
    public bool AllowsNullCollectionsFor(MemberMap memberMap = null) => memberMap?.AllowNull ?? AllowNullCollections;

    public bool MapDestinationPropertyToSource(TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string destMemberName, List<MemberInfo> members, bool reverseNamingConventions) =>
        MemberConfiguration.IsMatch(this, sourceTypeDetails, destType, destMemberType, destMemberName, members, reverseNamingConventions);

    /// <summary>The open generic configuration for exactly this pair, or null.</summary>
    public TypeMapConfiguration GetGenericMap(TypePair genericPair) => _openTypeMapConfigs.Find(genericPair);

    /// <summary>Drops what only building the configuration needed.</summary>
    internal void Clear()
    {
        _typeDetails.Clear();
        _typeMapConfigs = [];
    }

    /// <summary>Builds the maps, before any of them can look at another.</summary>
    internal void Register(IGlobalConfiguration configuration)
    {
        foreach (var config in WithReverseMaps().Where(config => config.DestinationTypeOverride == null))
        {
            var typeMap = new TypeMap(config.SourceType, config.DestinationType, this, config);
            config.Configure(typeMap);
            configuration.RegisterTypeMap(typeMap);
        }
    }

    /// <summary>Applies everything that depends on other maps.</summary>
    internal void Configure(IGlobalConfiguration configuration)
    {
        foreach (var config in WithReverseMaps())
        {
            if (config.DestinationTypeOverride != null)
            {
                configuration.RegisterAsMap(config);
                continue;
            }
            if (config.TypeMap.IncludeAllDerivedTypes)
            {
                IncludeAllDerived(configuration, config.TypeMap);
            }
            Configure(config.TypeMap, configuration);
        }
    }

    internal TypeMap CreateClosedGenericTypeMap(TypeMapConfiguration openMapConfig, TypePair closedTypes, IGlobalConfiguration configuration)
    {
        var closedMap = new TypeMap(closedTypes.SourceType, closedTypes.DestinationType, this, openMapConfig);
        lock (openMapConfig)
        {
            openMapConfig.Configure(closedMap);
        }
        Configure(closedMap, configuration);
        closedMap.CloseGenerics(openMapConfig, closedTypes);
        return closedMap;
    }

    // A map replaced by As has nothing to reverse.
    private IEnumerable<TypeMapConfiguration> WithReverseMaps()
    {
        foreach (var config in _typeMapConfigs)
        {
            yield return config;
            if (config is { DestinationTypeOverride: null, ReverseTypeMap: { } reverseMap })
            {
                yield return reverseMap;
            }
        }
    }

    private static void IncludeAllDerived(IGlobalConfiguration configuration, TypeMap typeMap)
    {
        foreach (var derivedMap in configuration.GetAllTypeMaps().Where(candidate => candidate != typeMap
            && typeMap.SourceType.IsAssignableFrom(candidate.SourceType) && typeMap.DestinationType.IsAssignableFrom(candidate.DestinationType)))
        {
            typeMap.IncludeDerivedTypes(derivedMap.Types);
        }
    }

    private void Configure(TypeMap typeMap, IGlobalConfiguration configuration)
    {
        if (typeMap.HasTypeConverter)
        {
            return;
        }
        RunActionsForAllMaps(typeMap);
        RunActionsForAllMembers(typeMap);
        ApplyBaseMaps(typeMap, configuration);
        ApplyDerivedMaps(typeMap, configuration);
        ApplyMemberMaps(typeMap, configuration);
    }

    private void RunActionsForAllMaps(TypeMap typeMap)
    {
        if (_allTypeMapActions.Length == 0)
        {
            return;
        }
        var expression = new MappingExpression(typeMap);
        foreach (var action in _allTypeMapActions)
        {
            action(typeMap, expression);
        }
        expression.Configure(typeMap);
    }

    private void RunActionsForAllMembers(TypeMap typeMap)
    {
        if (_allPropertyMapActions.Length == 0)
        {
            return;
        }
        foreach (var propertyMap in typeMap.PropertyMaps)
        {
            MemberConfigurationExpression expression = null;
            foreach (var action in _allPropertyMapActions.Where(action => action.Condition(propertyMap)))
            {
                expression ??= new(propertyMap.DestinationMember, typeMap.SourceType);
                action.Action(propertyMap, expression);
            }
            expression?.Configure(typeMap);
        }
    }

    private static void ApplyBaseMaps(TypeMap typeMap, IGlobalConfiguration configuration)
    {
        foreach (var baseMap in configuration.GetIncludedTypeMaps(typeMap.IncludedBaseTypes))
        {
            baseMap.IncludeDerivedTypes(typeMap.Types);
            typeMap.AddInheritedMap(baseMap);
        }
    }

    private static void ApplyDerivedMaps(TypeMap typeMap, IGlobalConfiguration configuration)
    {
        foreach (var derivedMap in configuration.GetIncludedTypeMaps(typeMap.IncludedDerivedTypes))
        {
            derivedMap.IncludeBaseTypes(typeMap.Types);
            derivedMap.AddInheritedMap(typeMap);
        }
    }

    private static void ApplyMemberMaps(TypeMap typeMap, IGlobalConfiguration configuration)
    {
        if (!typeMap.HasIncludedMembers)
        {
            return;
        }
        foreach (var expression in typeMap.GetAllIncludedMembers())
        {
            var childMap = configuration.GetIncludedTypeMap(expression.Body.Type, typeMap.DestinationType);
            var includedMember = new IncludedMember(childMap, expression);
            if (typeMap.AddMemberMap(includedMember))
            {
                ApplyMemberMaps(childMap, configuration);
                foreach (var nested in childMap.IncludedMembersTypeMaps)
                {
                    typeMap.AddMemberMap(includedMember.Chain(nested));
                }
            }
        }
    }
}
