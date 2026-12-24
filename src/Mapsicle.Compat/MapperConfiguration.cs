using System.Collections.Concurrent;
using AutoMapper.Features;
using AutoMapper.Internal.Mappers;
using AutoMapper.QueryableExtensions.Impl;

namespace AutoMapper;

/// <summary>A finished configuration. Building one is expensive, so create it once and share it. Safe to use from many threads.</summary>
public sealed class MapperConfiguration : IGlobalConfiguration
{
    private readonly IObjectMapper[] _mappers;
    private readonly ProfileMap[] _profiles;
    private readonly Dictionary<TypePair, TypeMap> _configuredMaps = [];
    private readonly Features<IRuntimeFeature> _features = new();
    private readonly Lazy<ProjectionBuilder> _projectionBuilder;
    private readonly ConcurrentDictionary<MapRequest, Lazy<Delegate>> _executionPlans = new();
    private readonly ConcurrentDictionary<TypePair, Lazy<TypeMap>> _runtimeMaps = new();
    private readonly Dictionary<TypePair, TypeMap> _resolvedMaps = [];
    private readonly bool _hasOpenMaps;
    private readonly bool _built;

    public MapperConfiguration(Action<IMapperConfigurationExpression> configure) : this(Collect(configure)) { }

    public MapperConfiguration(MapperConfigurationExpression configurationExpression)
    {
        ConfigurationExpression = configurationExpression;
        if (ConfigurationExpression.MethodMappingEnabled != false)
        {
            configurationExpression.IncludeSourceExtensionMethods(typeof(Enumerable));
        }
        _mappers = [.. configurationExpression.Mappers];
        _projectionBuilder = new(() => new(this, [.. ConfigurationExpression.ProjectionMappers]));
        // The global profile first: building it fills in the naming rules the others are merged with.
        _profiles = [new(configurationExpression), .. ConfigurationExpression.Profiles.Select(profile => new ProfileMap(profile, ConfigurationExpression))];
        _hasOpenMaps = _profiles.Any(profile => profile.OpenTypeMapsCount > 0);
        foreach (var feature in configurationExpression.Features)
        {
            feature.Configure(this);
        }
        Build();
        foreach (var profile in _profiles)
        {
            profile.Clear();
        }
        _built = true;
    }

    internal IGlobalConfigurationExpression ConfigurationExpression { get; }
    internal ProfileMap GlobalProfile => _profiles[0];

    public IMapper CreateMapper() => new Mapper(this);
    public IMapper CreateMapper(Func<Type, object> serviceCtor) => new Mapper(this, serviceCtor);

    public void AssertConfigurationIsValid() => new ConfigurationValidator(this).AssertConfigurationExpressionIsValid([.. _configuredMaps.Values]);

    public void CompileMappings()
    {
        foreach (var types in _resolvedMaps.Keys.Where(types => !types.ContainsGenericParameters).ToArray())
        {
            GetExecutionPlan(new(types));
        }
    }

    public LambdaExpression BuildExecutionPlan(Type sourceType, Type destinationType) => BuildExecutionPlan(new(new(sourceType, destinationType)));

    internal LambdaExpression BuildExecutionPlan(in MapRequest request)
    {
        var typeMap = ResolveTypeMap(request.RuntimeTypes) ?? ResolveTypeMap(request.RequestedTypes);
        return typeMap != null ? RequestPlans.ForTypeMap(request.RequestedTypes, typeMap) : RequestPlans.ForMapper(this, request, FindMapper(request.RuntimeTypes));
    }

    internal Delegate GetExecutionPlan(in MapRequest request) =>
        (_executionPlans.TryGetValue(request, out var plan) ? plan : AddExecutionPlan(request)).Value;

    // Apart from the lookup, because a method that captures its argument allocates for it on every call.
    private Lazy<Delegate> AddExecutionPlan(MapRequest request) => _executionPlans.GetOrAdd(request, new Lazy<Delegate>(() => CompileExecutionPlan(request)));

    private Delegate CompileExecutionPlan(in MapRequest request)
    {
        // The plan of a map is compiled once, for this and for every plan that calls it.
        if (request.RequestedTypes == request.RuntimeTypes && ResolveTypeMap(request.RuntimeTypes) is { } typeMap && typeMap.Types == request.RequestedTypes)
        {
            typeMap.CheckProjection();
            return typeMap.Plan.Compiled;
        }
        return BuildExecutionPlan(request).Compile();
    }

    internal TypeMap ResolveTypeMap(TypePair types)
    {
        if (_resolvedMaps.TryGetValue(types, out var typeMap))
        {
            return typeMap;
        }
        if (!_built)
        {
            typeMap = FindInheritedMap(types);
            _resolvedMaps[types] = typeMap;
            Seal(typeMap);
            return typeMap;
        }
        if (!_runtimeMaps.TryGetValue(types, out var found))
        {
            found = _runtimeMaps.GetOrAdd(types, new Lazy<TypeMap>(() => FindInheritedMap(types)));
        }
        typeMap = found.Value;
        // A generic map closed just now is sealed only after it is stored, because sealing it can
        // come back here for the same pair.
        if (typeMap is { MapExpression: null })
        {
            lock (typeMap)
            {
                typeMap.Seal(this);
            }
        }
        return typeMap;

        void Seal(TypeMap map)
        {
            if (map is { MapExpression: null })
            {
                map.Seal(this);
            }
        }
    }

    internal IObjectMapper FindMapper(TypePair types) => Array.Find(_mappers, mapper => mapper.IsMatch(types));

    IObjectMapper IGlobalConfiguration.FindMapper(TypePair types) => FindMapper(types);
    IEnumerable<IObjectMapper> IGlobalConfiguration.GetMappers() => _mappers;
    TypeMap IGlobalConfiguration.ResolveTypeMap(TypePair typePair) => ResolveTypeMap(typePair);
    TypeMap IGlobalConfiguration.ResolveTypeMap(Type sourceType, Type destinationType) => ResolveTypeMap(new(sourceType, destinationType));
    IReadOnlyCollection<TypeMap> IGlobalConfiguration.GetAllTypeMaps() => _configuredMaps.Values;
    TypeMap IGlobalConfiguration.FindTypeMapFor(TypePair typePair) => _configuredMaps.Find(typePair);
    TypeMap IGlobalConfiguration.FindTypeMapFor(Type sourceType, Type destinationType) => _configuredMaps.Find(new(sourceType, destinationType));
    TypeMap IGlobalConfiguration.FindTypeMapFor<TSource, TDestination>() => _configuredMaps.Find(new(typeof(TSource), typeof(TDestination)));
    void IGlobalConfiguration.RegisterTypeMap(TypeMap typeMap) => _configuredMaps[typeMap.Types] = typeMap;
    LambdaExpression IGlobalConfiguration.BuildExecutionPlan(in MapRequest mapRequest) => BuildExecutionPlan(mapRequest);
    Features<IRuntimeFeature> IGlobalConfiguration.Features => _features;
    IProjectionBuilder IGlobalConfiguration.ProjectionBuilder => _projectionBuilder.Value;
    ProfileMap[] IGlobalConfiguration.Profiles => _profiles;
    Func<Type, object> IGlobalConfiguration.ServiceCtor => ConfigurationExpression.ServiceCtor;
    bool IGlobalConfiguration.EnableNullPropagationForQueryMapping => ConfigurationExpression.EnableNullPropagationForQueryMapping ?? false;
    int IGlobalConfiguration.MaxExecutionPlanDepth => ConfigurationExpression.MaxExecutionPlanDepth + 1;
    int IGlobalConfiguration.RecursiveQueriesMaxDepth => ConfigurationExpression.RecursiveQueriesMaxDepth;

    Func<TSource, TDestination, ResolutionContext, TDestination> IGlobalConfiguration.GetExecutionPlan<TSource, TDestination>(in MapRequest mapRequest) =>
        (Func<TSource, TDestination, ResolutionContext, TDestination>)GetExecutionPlan(mapRequest);

    TypeMap IGlobalConfiguration.ResolveAssociatedTypeMap(TypePair types) =>
        ResolveTypeMap(types) ?? (FindMapper(types)?.AssociatedTypes(types) is { } itemTypes ? ResolveTypeMap(itemTypes) : null);

    TypeMap IGlobalConfiguration.GetIncludedTypeMap(Type sourceType, Type destinationType) => GetIncludedTypeMap(new(sourceType, destinationType));
    TypeMap IGlobalConfiguration.GetIncludedTypeMap(TypePair typePair) => GetIncludedTypeMap(typePair);
    TypeMap[] IGlobalConfiguration.GetIncludedTypeMaps(IReadOnlyCollection<TypePair> includedTypes) => [.. includedTypes.Select(GetIncludedTypeMap)];

    void IGlobalConfiguration.RegisterAsMap(TypeMapConfiguration typeMapConfiguration) =>
        _resolvedMaps[typeMapConfiguration.Types] = GetIncludedTypeMap(new(typeMapConfiguration.SourceType, typeMapConfiguration.DestinationTypeOverride));

    void IGlobalConfiguration.AssertConfigurationIsValid(TypeMap typeMap) => new ConfigurationValidator(this).AssertConfigurationIsValid([typeMap]);
    void IGlobalConfiguration.AssertConfigurationIsValid<TProfile>() => this.Internal().AssertConfigurationIsValid(typeof(TProfile).FullName);

    void IGlobalConfiguration.AssertConfigurationIsValid(string profileName)
    {
        if (Array.TrueForAll(_profiles, profile => profile.Name != profileName))
        {
            throw new ArgumentOutOfRangeException(nameof(profileName), $"Cannot find any profiles with the name '{profileName}'.");
        }
        new ConfigurationValidator(this).AssertConfigurationIsValid([.. _configuredMaps.Values.Where(typeMap => typeMap.Profile.Name == profileName)]);
    }

    private static MapperConfigurationExpression Collect(Action<IMapperConfigurationExpression> configure)
    {
        var expression = new MapperConfigurationExpression();
        configure(expression);
        return expression;
    }

    private void Build()
    {
        foreach (var profile in _profiles)
        {
            profile.Register(this);
        }
        foreach (var profile in _profiles)
        {
            profile.Configure(this);
        }
        foreach (var typeMap in _configuredMaps.Values)
        {
            _resolvedMaps[typeMap.Types] = typeMap;
            foreach (var derivedMap in DerivedMaps(typeMap))
            {
                _resolvedMaps.AddIfMissing(new(derivedMap.SourceType, typeMap.DestinationType), derivedMap);
            }
        }
        foreach (var typeMap in _configuredMaps.Values)
        {
            typeMap.Seal(this);
        }
        foreach (var feature in _features)
        {
            feature.Seal(this);
        }
    }

    /// <summary>The maps included by this one, and by those, a parent always before its children.</summary>
    private List<TypeMap> DerivedMaps(TypeMap typeMap)
    {
        var maps = new List<TypeMap>();
        AddDerivedOf(typeMap);
        return maps;

        void AddDerivedOf(TypeMap parent)
        {
            foreach (var types in parent.IncludedDerivedTypes)
            {
                var derivedMap = GetIncludedTypeMap(types);
                maps.Add(derivedMap);
                AddDerivedOf(derivedMap);
            }
        }
    }

    private TypeMap GetIncludedTypeMap(TypePair types)
    {
        if (_configuredMaps.TryGetValue(types, out var typeMap))
        {
            return typeMap;
        }
        // Only the exact pair will do, but it can come from an open generic map.
        typeMap = ResolveTypeMap(types);
        return typeMap?.Types == types ? typeMap : throw TypeMap.MissingMapException(types);
    }

    /// <summary>
    /// The map for the pair, or for the nearest base types: every source type is tried against one
    /// destination type before moving to the next destination type.
    /// </summary>
    private TypeMap FindInheritedMap(TypePair types)
    {
        if (CloseGenericMap(types) is { } closed)
        {
            return closed;
        }
        var sourceTypes = NearestFirst(types.SourceType);
        foreach (var destinationType in NearestFirst(types.DestinationType))
        {
            foreach (var sourceType in sourceTypes)
            {
                var candidate = new TypePair(sourceType, destinationType);
                if (candidate == types)
                {
                    continue;
                }
                if (_resolvedMaps.TryGetValue(candidate, out var typeMap))
                {
                    if (typeMap != null)
                    {
                        return typeMap;
                    }
                }
                else if (CloseGenericMap(candidate) is { } closedCandidate)
                {
                    return closedCandidate;
                }
            }
        }
        return null;
    }

    /// <summary>The type, its base types, then its interfaces with those declared lowest first.</summary>
    private static List<Type> NearestFirst(Type type)
    {
        var interfaces = type.GetInterfaces();
        var last = interfaces.Length - 1;
        var types = new List<Type> { type };
        for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
        {
            types.Add(baseType);
            foreach (var inherited in baseType.GetInterfaces())
            {
                var index = Array.LastIndexOf(interfaces, inherited);
                (interfaces[index], interfaces[last]) = (interfaces[last], interfaces[index]);
            }
        }
        types.AddRange(interfaces);
        return types;
    }

    private TypeMap CloseGenericMap(TypePair types)
    {
        if (!_hasOpenMaps || !types.IsConstructedGenericType)
        {
            return null;
        }
        var definitions = types.GetTypeDefinitionIfGeneric();
        var openMap = _configuredMaps.Find(new(definitions.SourceType, types.DestinationType))
            ?? _configuredMaps.Find(new(types.SourceType, definitions.DestinationType))
            ?? _configuredMaps.Find(definitions);
        TypeMap resolved = null;
        var closedTypes = types;
        if (openMap == null)
        {
            // Not configured itself, but it can stand for one that is: As, or an included derived map.
            if (!_resolvedMaps.TryGetValue(definitions, out resolved) || !resolved.Types.ContainsGenericParameters)
            {
                return resolved;
            }
            openMap = resolved;
            closedTypes = resolved.Types.CloseGenericTypes(types);
        }
        if (openMap.Profile.GetGenericMap(openMap.Types) is not { } configuration)
        {
            return null;
        }
        var closedMap = openMap.Profile.CreateClosedGenericTypeMap(configuration, closedTypes, this);
        resolved?.CopyInheritedMapsTo(closedMap);
        return closedMap;
    }
}
