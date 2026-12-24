using System.Runtime.CompilerServices;
using AutoMapper.Features;

namespace AutoMapper;

/// <summary>The finished configuration of one pair of types.</summary>
[DebuggerDisplay("{SourceType.Name} -> {DestinationType.Name}")]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class TypeMap
{
    private static readonly LambdaExpression ProjectionOnly = Expression.Lambda(Expression.Empty());
    private static readonly MethodInfo CreateProxyMethod = ExpressionTools.Method(typeof(ObjectFactory), nameof(ObjectFactory.CreateInterfaceProxy));

    private readonly List<PropertyMap> _propertyMaps = [];
    private readonly List<PathMap> _pathMaps = [];
    private readonly List<TypePair> _includedDerivedTypes = [];
    private readonly List<TypePair> _includedBaseTypes = [];
    private readonly List<LambdaExpression> _beforeMapActions = [];
    private readonly List<LambdaExpression> _afterMapActions = [];
    private readonly List<ValueTransformerConfiguration> _valueTransformers = [];
    private readonly List<IncludedMember> _includedMembersTypeMaps = [];
    private readonly List<TypeMap> _inheritedTypeMaps = [];
    private readonly List<SourceMemberConfig> _sourceMemberConfigs = [];
    private Features<IRuntimeFeature> _features;
    private PlanSlot _plan;
    private bool _sealed;

    public TypeMap(Type sourceType, Type destinationType, ProfileMap profile, TypeMapConfiguration typeMapConfiguration, List<MemberInfo> sourceMembers = null)
    {
        Types = new(sourceType, destinationType);
        Profile = profile;
        if (typeMapConfiguration?.HasTypeConverter is true)
        {
            return;
        }
        SourceTypeDetails = profile.CreateTypeDetails(sourceType);
        DestinationTypeDetails = profile.CreateTypeDetails(destinationType);
        MatchByConvention(typeMapConfiguration, sourceMembers ?? []);
        foreach (var member in SourceTypeDetails.ReadAccessors.Where(member => member.Has<IgnoreMapAttribute>()))
        {
            FindOrCreateSourceMemberConfigFor(member).Ignored = true;
        }
    }

    public TypePair Types { get; }
    public Type SourceType => Types.SourceType;
    public Type DestinationType => Types.DestinationType;
    public ProfileMap Profile { get; }
    public TypeDetails SourceTypeDetails { get; private set; }
    public TypeDetails DestinationTypeDetails { get; private set; }
    public MemberInfo[] DestinationSetters => DestinationTypeDetails.WriteAccessors;
    public ConstructorParameters[] DestinationConstructors => DestinationTypeDetails.Constructors;

    /// <summary>The expression that maps the pair. Null until the configuration is built, and for an open generic pair.</summary>
    public LambdaExpression MapExpression { get; private set; }

    /// <summary>Whether this came from CreateProjection, so only ProjectTo can use it.</summary>
    public bool Projection { get; set; }

    public ConstructorMap ConstructorMap { get; set; }
    public Execution.TypeConverter TypeConverter { get; set; }
    public LambdaExpression CustomCtorFunction { get; set; }
    public MemberList ConfiguredMemberList { get; set; }
    public bool IncludeAllDerivedTypes { get; set; }
    public bool PreserveReferences { get; set; }
    public int MaxDepth { get; set; }
    public bool DisableConstructorValidation { get; set; }
    public LambdaExpression[] IncludedMembers { get; set; } = [];
    public string[] IncludedMembersNames { get; set; } = [];
    public Features<IRuntimeFeature> Features => _features ??= new();

    public LambdaExpression CustomMapExpression => TypeConverter?.ProjectToExpression;
    public LambdaExpression CustomCtorExpression => CustomCtorFunction is { Parameters.Count: 1 } ? CustomCtorFunction : null;
    public bool ConstructorMapping => ConstructorMap is { CanResolve: true };
    public bool CustomConstruction => CustomCtorFunction != null;
    public bool HasTypeConverter => TypeConverter != null;
    public bool HasIncludedMembers => IncludedMembers.Length > 0 || IncludedMembersNames.Length > 0;
    public bool HasDerivedTypesToInclude => _includedDerivedTypes.Count > 0;
    public bool ShouldCheckForValid => ConfiguredMemberList != MemberList.None && !HasTypeConverter;

    /// <summary>Whether anything beyond the members of the pair was configured.</summary>
    public bool HasDetails => _pathMaps.Count + _includedDerivedTypes.Count + _includedBaseTypes.Count + _beforeMapActions.Count + _afterMapActions.Count
        + _valueTransformers.Count + _includedMembersTypeMaps.Count + _inheritedTypeMaps.Count + _sourceMemberConfigs.Count > 0 || _features is { Count: > 0 };

    public IReadOnlyCollection<PropertyMap> PropertyMaps => _propertyMaps;
    public IReadOnlyCollection<PathMap> PathMaps => _pathMaps;
    public IReadOnlyCollection<TypePair> IncludedDerivedTypes => _includedDerivedTypes;
    public IReadOnlyCollection<TypePair> IncludedBaseTypes => _includedBaseTypes;
    public IReadOnlyCollection<LambdaExpression> BeforeMapActions => _beforeMapActions;
    public IReadOnlyCollection<LambdaExpression> AfterMapActions => _afterMapActions;
    public IReadOnlyCollection<ValueTransformerConfiguration> ValueTransformers => _valueTransformers;
    public IReadOnlyCollection<IncludedMember> IncludedMembersTypeMaps => _includedMembersTypeMaps;

    public IEnumerable<MemberMap> MemberMaps
    {
        get
        {
            IEnumerable<MemberMap> members = [.. _propertyMaps, .. _pathMaps];
            return ConstructorMapping ? members.Concat(ConstructorMap.CtorParams) : members;
        }
    }

    public bool PassesCtorValidation =>
        DisableConstructorValidation
        || CustomConstruction
        || ConstructorMapping
        || DestinationType.IsAbstract
        || DestinationType.IsValueType
        || TypeDetails.GetConstructors(DestinationType, Profile).Any(constructor => constructor.AllParametersOptional());

    public static Exception MissingMapException(TypePair types) => MissingMapException(types.SourceType, types.DestinationType);

    public static Exception MissingMapException(Type sourceType, Type destinationType) => new InvalidOperationException(
        $"Missing map from {sourceType} to {destinationType}. Create using CreateMap<{sourceType.Name}, {destinationType.Name}>.");

    public void CheckProjection()
    {
        if (Projection)
        {
            throw new AutoMapperConfigurationException("CreateProjection works with ProjectTo, not with Map.", MissingMapException(Types));
        }
    }

    /// <summary>Advice added to an error when the chosen constructor is the copy constructor of a record.</summary>
    public string CheckRecord() => ConstructorMap?.Ctor is { IsFamily: true } constructor && constructor.Has<CompilerGeneratedAttribute>()
        ? " When mapping to records, consider using only public constructors. See https://docs.automapper.org/en/latest/Construction.html."
        : null;

    /// <summary>Calls this map's compiled plan, which is shared by every plan that uses it.</summary>
    public Expression Invoke(Expression source, Expression destination) => Plan.Call(source.To(SourceType), destination.To(DestinationType));

    internal PlanSlot Plan => _plan ??= PlanSlot.Create(this);

    public bool ConstructorParameterMatches(string destinationPropertyName) => ConstructorMapping && ConstructorMap[destinationPropertyName] != null;

    /// <summary>Closes an open generic resolver with this map's own type arguments.</summary>
    public Type MakeGenericType(Type type) => !type.IsGenericTypeDefinition ? type : type.MakeGenericType(
        [.. SourceType.GenericTypeArguments.Concat(DestinationType.GenericTypeArguments).Take(type.GenericParametersCount())]);

    public IEnumerable<LambdaExpression> GetAllIncludedMembers() => IncludedMembersNames.Length == 0 || SourceType.ContainsGenericParameters
        ? IncludedMembers
        : IncludedMembers.Concat(IncludedMembersNames.Select(name => ReflectionHelper.GetMemberPath(SourceType, name, this).ToLambda()));

    /// <summary>The members validation should report: destination ones with no source, or source ones not used.</summary>
    public string[] GetUnmappedPropertyNames()
    {
        var mapped = MemberMaps.Where(member => member.IsMapped);
        var unmapped = ConfiguredMemberList == MemberList.Destination
            ? Names(Profile.CreateTypeDetails(DestinationType).WriteAccessors)
                .Where(name => !ConstructorParameterMatches(name))
                .Except(mapped.Select(member => member.DestinationName))
                .Except(_pathMaps.Select(path => path.MemberPath.First.Name))
            : Names(Profile.CreateTypeDetails(SourceType).ReadAccessors)
                .Except(mapped.Select(member => member.GetSourceMemberName()))
                .Except(IncludedMembersNames)
                .Except(IncludedMembers.Select(member => member.SingleMember()?.Name))
                .Except(_sourceMemberConfigs.Where(member => member.Ignored).Select(member => member.SourceMember.Name));
        return [.. unmapped.Where(name => !Profile.GlobalIgnores.Any(name.StartsWith))];

        static IEnumerable<string> Names(MemberInfo[] members) => members.Select(member => member.Name);
    }

    public PropertyMap FindOrCreatePropertyMapFor(MemberInfo destinationProperty, Type destinationPropertyType) =>
        FindPropertyMap(destinationProperty.Name) ?? Add(new(destinationProperty, destinationPropertyType, this));

    public PathMap FindOrCreatePathMapFor(LambdaExpression destinationExpression, MemberPath path, TypeMap typeMap)
    {
        if (FindPathMap(path) is { } existing)
        {
            return existing;
        }
        var pathMap = new PathMap(destinationExpression, path, typeMap);
        _pathMaps.Add(pathMap);
        return pathMap;
    }

    public SourceMemberConfig FindOrCreateSourceMemberConfigFor(MemberInfo sourceMember)
    {
        var config = _sourceMemberConfigs.Find(existing => existing.SourceMember == sourceMember);
        if (config == null)
        {
            config = new(sourceMember);
            _sourceMemberConfigs.Add(config);
        }
        return config;
    }

    public void IncludeDerivedTypes(TypePair derivedTypes)
    {
        CheckDifferent(derivedTypes);
        _includedDerivedTypes.TryAdd(derivedTypes);
    }

    public void IncludeBaseTypes(TypePair baseTypes)
    {
        CheckDifferent(baseTypes);
        _includedBaseTypes.TryAdd(baseTypes);
    }

    public void AddBeforeMapAction(LambdaExpression beforeMap) => _beforeMapActions.TryAdd(beforeMap);
    public void AddAfterMapAction(LambdaExpression afterMap) => _afterMapActions.TryAdd(afterMap);
    public void AddValueTransformation(ValueTransformerConfiguration config) => _valueTransformers.Add(config);
    public void AddInheritedMap(TypeMap inheritedTypeMap) => _inheritedTypeMaps.TryAdd(inheritedTypeMap);
    public bool AddMemberMap(IncludedMember includedMember) => _includedMembersTypeMaps.TryAdd(includedMember);
    public void CloseGenerics(TypeMapConfiguration openMapConfig, TypePair closedTypes) => TypeConverter?.CloseGenerics(openMapConfig, closedTypes);

    public void ConstructUsingServiceLocator() => CustomCtorFunction = Expression.Lambda(ContextCalls.CreateInstance(DestinationType));
    public void AsProxy() => CustomCtorFunction = Expression.Lambda(Expression.Call(CreateProxyMethod, Expression.Constant(DestinationType)));

    internal void CopyInheritedMapsTo(TypeMap typeMap) => typeMap._inheritedTypeMaps.AddMissing(_inheritedTypeMaps);

    internal bool CanConstructorMap() => Profile.ConstructorMappingEnabled && !DestinationType.IsAbstract &&
        !CustomConstruction && !HasTypeConverter && DestinationConstructors.Length > 0;

    internal void IgnorePaths(MemberInfo destinationMember)
    {
        foreach (var pathMap in _pathMaps.Where(pathMap => pathMap.MemberPath.First == destinationMember))
        {
            pathMap.Ignored = true;
        }
    }

    /// <summary>Property maps, sorted when any of them has a mapping order.</summary>
    internal List<PropertyMap> OrderedPropertyMaps()
    {
        if (_propertyMaps.Exists(propertyMap => propertyMap.MappingOrder != null))
        {
            _propertyMaps.Sort((left, right) => Comparer<int?>.Default.Compare(left.MappingOrder, right.MappingOrder));
        }
        return _propertyMaps;
    }

    /// <summary>Applies what is inherited and builds the plan. Later calls do nothing.</summary>
    public void Seal(IGlobalConfiguration configuration)
    {
        if (_sealed)
        {
            return;
        }
        _sealed = true;
        ApplyInheritance(configuration);
        _features?.Seal(configuration);
        MapExpression = Projection ? ProjectionOnly : Types.ContainsGenericParameters ? null : new TypeMapPlanBuilder((MapperConfiguration)configuration, this).Build();
        SourceTypeDetails = null;
        DestinationTypeDetails = null;
    }

    private void ApplyInheritance(IGlobalConfiguration configuration)
    {
        foreach (var inherited in _inheritedTypeMaps)
        {
            inherited.Seal(configuration);
            _includedMembersTypeMaps.AddMissing(inherited._includedMembersTypeMaps);
        }
        foreach (var includedMember in _includedMembersTypeMaps)
        {
            includedMember.TypeMap.Seal(configuration);
            ApplyIncludedMember(includedMember);
        }
        foreach (var inherited in _inheritedTypeMaps)
        {
            ApplyInheritedMap(inherited);
        }
    }

    private void ApplyIncludedMember(IncludedMember includedMember)
    {
        var childMap = includedMember.TypeMap;
        var properties = childMap._propertyMaps.Where(property => property.CanResolveValue && FindPropertyMap(property.DestinationName) == null)
            .Select(property => new PropertyMap(property, this, includedMember)).ToArray();
        var paths = PathsMissingHere(childMap);
        var filledConstructor = ConstructorMap?.ApplyMap(childMap, includedMember) is true;
        if (properties.Length == 0 && paths.Length == 0 && !filledConstructor)
        {
            return;
        }
        foreach (var property in properties)
        {
            Add(property);
            foreach (var transformer in childMap._valueTransformers)
            {
                property.AddValueTransformation(transformer);
            }
        }
        _beforeMapActions.AddMissing(childMap._beforeMapActions.Select(includedMember.Chain));
        _afterMapActions.AddMissing(childMap._afterMapActions.Select(includedMember.Chain));
        _pathMaps.AddRange(paths.Select(path => new PathMap(path, this, includedMember)));
    }

    private void ApplyInheritedMap(TypeMap inherited)
    {
        foreach (var property in inherited._propertyMaps.Where(property => property.IsMapped))
        {
            if (FindPropertyMap(property.DestinationName) is { } existing)
            {
                existing.ApplyInheritedPropertyMap(property);
            }
            else
            {
                Add(new(property, this));
            }
        }
        ConstructorMap?.ApplyMap(inherited);
        _beforeMapActions.AddMissing(inherited._beforeMapActions);
        _afterMapActions.AddMissing(inherited._afterMapActions);
        _sourceMemberConfigs.AddRange(inherited._sourceMemberConfigs
            .Where(member => !_sourceMemberConfigs.Exists(existing => existing.SourceMember == member.SourceMember)).ToArray());
        _pathMaps.AddRange(PathsMissingHere(inherited));
        _valueTransformers.InsertRange(0, inherited._valueTransformers);
    }

    private void MatchByConvention(TypeMapConfiguration configuration, List<MemberInfo> sourceMembers)
    {
        var isReverseMap = configuration?.IsReverseMap is true;
        foreach (var member in DestinationTypeDetails.WriteAccessors)
        {
            if (configuration?.GetDestinationMemberConfiguration(member)?.Ignored is true || Profile.GlobalIgnores.Contains(member.Name))
            {
                continue;
            }
            var memberType = member.GetMemberType();
            if (member.Has<IgnoreMapAttribute>())
            {
                Add(new(member, memberType, this) { Ignored = true });
                continue;
            }
            sourceMembers.Clear();
            if (Profile.MapDestinationPropertyToSource(SourceTypeDetails, DestinationType, memberType, member.Name, sourceMembers, isReverseMap))
            {
                Add(new(member, memberType, this)).MapByConvention([.. sourceMembers]);
            }
        }
    }

    private PropertyMap Add(PropertyMap propertyMap)
    {
        _propertyMaps.Add(propertyMap);
        return propertyMap;
    }

    private PropertyMap FindPropertyMap(string name) => _propertyMaps.Find(propertyMap => propertyMap.DestinationName == name);
    private PathMap FindPathMap(MemberPath path) => _pathMaps.Find(pathMap => pathMap.MemberPath == path);
    private PathMap[] PathsMissingHere(TypeMap other) => [.. other._pathMaps.Where(pathMap => FindPathMap(pathMap.MemberPath) == null)];

    private void CheckDifferent(TypePair types)
    {
        if (types == Types)
        {
            throw new InvalidOperationException(
                $"You cannot include a type map into itself.{Environment.NewLine}Source type: {types.SourceType.FullName}{Environment.NewLine}Destination type: {types.DestinationType.FullName}");
        }
    }
}
