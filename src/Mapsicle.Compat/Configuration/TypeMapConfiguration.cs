using AutoMapper.Features;

namespace AutoMapper.Configuration;

/// <summary>What one CreateMap call collected, replayed onto a <see cref="TypeMap"/> when the configuration is built.</summary>
/// <remarks>An open generic map is replayed once for each closed pair it is used for.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class TypeMapConfiguration(MemberList memberList, TypePair types)
{
    private readonly MemberList _memberList = memberList;
    private Features<IMappingFeature> _features;

    public TypePair Types { get; } = types;
    public Type SourceType => Types.SourceType;
    public Type DestinationType => Types.DestinationType;

    /// <summary>The derived destination named by As, whose map replaces this one.</summary>
    public Type DestinationTypeOverride { get; protected set; }

    public bool IsReverseMap { get; set; }
    public bool HasTypeConverter { get; protected set; }
    public TypeMap TypeMap { get; private set; }
    public TypeMapConfiguration ReverseTypeMap => ReverseMapExpression;
    public Features<IMappingFeature> Features => _features ??= new();
    public List<ValueTransformerConfiguration> ValueTransformers { get; } = [];

    protected bool Projection { get; set; }
    protected TypeMapConfiguration ReverseMapExpression { get; set; }
    protected List<Action<TypeMap>> TypeMapActions { get; } = [];
    protected List<IPropertyMapConfiguration> MemberConfigurations { get; } = [];
    protected List<ISourceMemberConfiguration> SourceMemberConfigurations { get; } = [];
    protected List<ICtorParameterConfiguration> CtorParamConfigurations { get; } = [];

    public void Configure(TypeMap typeMap)
    {
        TypeMap = typeMap;
        typeMap.Projection = Projection;
        typeMap.ConfiguredMemberList = _memberList;
        var configured = MemberConfigurations.Count;
        foreach (var action in TypeMapActions)
        {
            action(typeMap);
        }
        if (typeMap.ConstructorMap == null && typeMap.CanConstructorMap())
        {
            typeMap.ConstructorMap = MatchConstructor(typeMap);
        }
        foreach (var member in MemberConfigurations.Take(configured))
        {
            member.Configure(typeMap);
        }
        // After the members configured one by one, or MapFrom would write a member marked as never mapped.
        // Before those ForAllMembers adds, which win over the attribute in versions 9 and 10 too.
        foreach (var member in typeMap.DestinationSetters.Where(IsGuarded))
        {
            typeMap.FindOrCreatePropertyMapFor(member, member.GetMemberType()).Ignored = true;
            typeMap.IgnorePaths(member);
        }
        foreach (var member in MemberConfigurations.Skip(configured))
        {
            member.Configure(typeMap);
        }
        foreach (var member in SourceMemberConfigurations)
        {
            member.Configure(typeMap);
        }
        foreach (var parameter in CtorParamConfigurations)
        {
            parameter.Configure(typeMap);
        }
        foreach (var transformer in ValueTransformers)
        {
            typeMap.AddValueTransformation(transformer);
        }
        if (_features != null)
        {
            foreach (var feature in _features)
            {
                feature.Configure(typeMap);
            }
        }
        if (ReverseMapExpression != null)
        {
            ConfigureReverseMap(typeMap);
        }
    }

    /// <summary>What was configured by name for this destination member, or null.</summary>
    public IPropertyMapConfiguration GetDestinationMemberConfiguration(MemberInfo destinationMember) =>
        MemberConfigurations.Find(configuration => configuration.DestinationMember == destinationMember);

    // By name, because the lambda in ForMember names the member where it was first declared. The one a
    // class overrides it with looked like another member, and ForAllOtherMembers ignored it.
    private protected MemberInfo[] NotConfigured(IEnumerable<MemberInfo> members) =>
        members.Where(member => !IsGuarded(member) && !MemberConfigurations.Exists(configuration => configuration.DestinationMember?.Name == member.Name)).ToArray();

    /// <summary>Whether [IgnoreMap] keeps this destination member as it is.</summary>
    /// <remarks>In a reversed map the attribute guards the member that the marked one would be read into.</remarks>
    private bool IsGuarded(MemberInfo member) => member.Has<IgnoreMapAttribute>()
        || (IsReverseMap && Array.Exists(TypeMap.SourceTypeDetails.WriteAccessors, source => source.Name == member.Name && source.Has<IgnoreMapAttribute>()));

    protected abstract void IgnoreDestinationMember(MemberInfo property, bool ignorePaths = true);

    protected void ReverseMapCore(TypeMapConfiguration reverseMap)
    {
        ReverseMapExpression = reverseMap;
        reverseMap.MemberConfigurations.AddRange(MemberConfigurations.Select(member => member.Reverse()).Where(member => member != null));
        _features?.ReverseTo(reverseMap.Features);
    }

    /// <summary>Members configured from the whole source object, which the reverse map reads back with IncludeMembers.</summary>
    protected IEnumerable<IPropertyMapConfiguration> MapToSourceMembers() =>
        MemberConfigurations.Where(member => member.SourceExpression is { } source && source.Body == source.Parameters[0]);

    protected void ForSourceMemberCore(string sourceMemberName, Action<ISourceMemberConfigurationExpression> memberOptions) =>
        ForSourceMemberCore(SourceType.GetFieldOrProperty(sourceMemberName), memberOptions);

    protected void ForSourceMemberCore(MemberInfo memberInfo, Action<ISourceMemberConfigurationExpression> memberOptions)
    {
        var configuration = new SourceMappingExpression(memberInfo);
        memberOptions(configuration);
        SourceMemberConfigurations.Add(configuration);
    }

    protected void IncludeCore(Type derivedSourceType, Type derivedDestinationType)
    {
        var derivedTypes = new TypePair(derivedSourceType, derivedDestinationType);
        derivedTypes.CheckIsDerivedFrom(Types);
        TypeMapActions.Add(typeMap => typeMap.IncludeDerivedTypes(derivedTypes));
    }

    protected void IncludeBaseCore(Type sourceBase, Type destinationBase)
    {
        var baseTypes = new TypePair(sourceBase, destinationBase);
        Types.CheckIsDerivedFrom(baseTypes);
        TypeMapActions.Add(typeMap => typeMap.IncludeBaseTypes(baseTypes));
    }

    /// <summary>
    /// Takes the first constructor, longest first, whose every parameter is matched, optional or
    /// configured. With none, the last one tried is kept so an inherited map can still complete it.
    /// </summary>
    private ConstructorMap MatchConstructor(TypeMap typeMap)
    {
        var constructorMap = new ConstructorMap();
        foreach (var (constructor, parameters) in typeMap.DestinationConstructors)
        {
            constructorMap.Reset(constructor);
            var matched = true;
            foreach (var parameter in parameters)
            {
                if (parameter.Name == null)
                {
                    constructorMap.CanResolve = false;
                    return constructorMap;
                }
                var sourceMembers = new List<MemberInfo>();
                var found = typeMap.Profile.MapDestinationPropertyToSource(typeMap.SourceTypeDetails, constructor.DeclaringType,
                    parameter.ParameterType, parameter.Name, sourceMembers, IsReverseMap);
                matched &= found || parameter.IsOptional || CtorParamConfigurations.Exists(configured => configured.CtorParamName == parameter.Name);
                constructorMap.AddParameter(parameter, sourceMembers, typeMap);
            }
            if (matched)
            {
                constructorMap.CanResolve = true;
                break;
            }
        }
        return constructorMap;
    }

    private void ConfigureReverseMap(TypeMap typeMap)
    {
        if (!typeMap.Types.ContainsGenericParameters)
        {
            foreach (var propertyMap in typeMap.PropertyMaps)
            {
                // Only a flattened path of properties can be written back.
                if (propertyMap.SourceMembers is { Length: > 1 } sourceMembers && !Array.Exists(sourceMembers, member => member is MethodInfo))
                {
                    ReverseMapPath(new(sourceMembers), new[] { propertyMap.DestinationMember }.ToLambda());
                }
            }
        }
        foreach (var ignored in typeMap.PropertyMaps.Where(propertyMap => propertyMap.Ignored))
        {
            ReverseMapExpression.ForSourceMemberCore(ignored.DestinationName, options => options.DoNotValidate());
        }
        foreach (var derived in typeMap.IncludedDerivedTypes)
        {
            ReverseMapExpression.IncludeCore(derived.DestinationType, derived.SourceType);
        }
        foreach (var @base in typeMap.IncludedBaseTypes)
        {
            ReverseMapExpression.IncludeBaseCore(@base.DestinationType, @base.SourceType);
        }
        foreach (var includedMember in typeMap.IncludedMembers)
        {
            if (includedMember.IsMemberPath(out _))
            {
                var whole = Expression.Parameter(typeMap.DestinationType, "source");
                ReverseMapPath(new(includedMember.GetMembersChain()), Expression.Lambda(whole, whole));
            }
        }
    }

    private void ReverseMapPath(MemberPath path, LambdaExpression source) => ReverseMapExpression.TypeMapActions.Add(reverseMap =>
    {
        var destination = Expression.Parameter(reverseMap.DestinationType, "destination");
        reverseMap.FindOrCreatePathMapFor(Expression.Lambda(path.Members.Read(destination), destination), path, reverseMap).MapFrom(source);
    });
}

/// <summary>Records that validation should skip a source member.</summary>
public sealed class SourceMappingExpression(MemberInfo sourceMember) : ISourceMemberConfigurationExpression, ISourceMemberConfiguration
{
    private bool _ignored;

    public void DoNotValidate() => _ignored = true;

    public void Configure(TypeMap typeMap)
    {
        var configuration = typeMap.FindOrCreateSourceMemberConfigFor(sourceMember);
        configuration.Ignored |= _ignored;
    }
}

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SourceMemberConfig(MemberInfo sourceMember)
{
    public MemberInfo SourceMember { get; } = sourceMember;
    public bool Ignored { get; set; }
}
