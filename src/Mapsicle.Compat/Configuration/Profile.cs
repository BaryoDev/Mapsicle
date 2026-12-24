using System.Runtime.CompilerServices;
using AutoMapper.Configuration.Conventions;

namespace AutoMapper;

/// <summary>What a profile collected, read once when the configuration is built.</summary>
public interface IProfileConfiguration
{
    bool? FieldMappingEnabled { get; }
    bool? MethodMappingEnabled { get; }
    bool? ConstructorMappingEnabled { get; }
    bool? AllowNullDestinationValues { get; }
    bool? AllowNullCollections { get; }
    bool? EnableNullPropagationForQueryMapping { get; }
    IReadOnlyCollection<Action<TypeMap, IMappingExpression>> AllTypeMapActions { get; }
    IReadOnlyCollection<PropertyMapAction> AllPropertyMapActions { get; }
    IReadOnlyCollection<MethodInfo> SourceExtensionMethods { get; }
    Func<PropertyInfo, bool> ShouldMapProperty { get; }
    Func<FieldInfo, bool> ShouldMapField { get; }
    Func<MethodInfo, bool> ShouldMapMethod { get; }
    Func<ConstructorInfo, bool> ShouldUseConstructor { get; }
    string ProfileName { get; }
    IReadOnlyCollection<string> GlobalIgnores { get; }
    INamingConvention SourceMemberNamingConvention { get; }
    INamingConvention DestinationMemberNamingConvention { get; }
    IReadOnlyCollection<TypeMapConfiguration> TypeMapConfigs { get; }
    IReadOnlyCollection<TypeMapConfiguration> OpenTypeMapConfigs { get; }
    IReadOnlyCollection<ValueTransformerConfiguration> ValueTransformers { get; }
}

public readonly record struct PropertyMapAction(Func<PropertyMap, bool> Condition, Action<PropertyMap, IMemberConfigurationExpression> Action);

/// <summary>A group of maps and settings. Derive from it and call CreateMap in the constructor.</summary>
public class Profile : IProfileExpressionInternal, IProfileConfiguration
{
    private readonly List<string> _prefixes = ["Get"];
    private readonly List<string> _postfixes = [];
    private readonly List<TypeMapConfiguration> _typeMapConfigs = [];
    private readonly List<TypeMapConfiguration> _openTypeMapConfigs = [];
    private readonly List<PropertyMapAction> _allPropertyMapActions = [];
    private readonly List<Action<TypeMap, IMappingExpression>> _allTypeMapActions = [];
    private readonly List<string> _globalIgnores = [];
    private readonly List<MethodInfo> _sourceExtensionMethods = [];
    private readonly PrePostfixName _prePostfixName = new();
    private readonly MemberConfiguration _memberConfiguration = new();
    private ReplaceName _replaceName;
    private bool? _constructorMappingEnabled;

    protected Profile()
    {
        ProfileName = GetType().FullName;
        _memberConfiguration.NameToMemberMappers.Add(_prePostfixName);
    }

    protected internal Profile(string profileName) : this() => ProfileName = profileName;

    protected internal Profile(string profileName, Action<IProfileExpression> configurationAction) : this(profileName) => configurationAction(this);

    public virtual string ProfileName { get; }
    public bool? AllowNullDestinationValues { get; set; }
    public bool? AllowNullCollections { get; set; }
    public bool? EnableNullPropagationForQueryMapping { get; set; }
    public Func<PropertyInfo, bool> ShouldMapProperty { get; set; }
    public Func<FieldInfo, bool> ShouldMapField { get; set; }
    public Func<MethodInfo, bool> ShouldMapMethod { get; set; }
    public Func<ConstructorInfo, bool> ShouldUseConstructor { get; set; }
    public List<ValueTransformerConfiguration> ValueTransformers { get; } = [];

    public INamingConvention SourceMemberNamingConvention
    {
        get => _memberConfiguration.SourceNamingConvention;
        set => _memberConfiguration.SourceNamingConvention = value;
    }

    public INamingConvention DestinationMemberNamingConvention
    {
        get => _memberConfiguration.DestinationNamingConvention;
        set => _memberConfiguration.DestinationNamingConvention = value;
    }

    bool? IProfileExpressionInternal.MethodMappingEnabled { get; set; }
    bool? IProfileExpressionInternal.FieldMappingEnabled { get; set; }
    MemberConfiguration IProfileExpressionInternal.MemberConfiguration => _memberConfiguration;
    List<string> IProfileExpressionInternal.Prefixes => _prefixes;
    List<string> IProfileExpressionInternal.Postfixes => _postfixes;

    bool? IProfileConfiguration.ConstructorMappingEnabled => _constructorMappingEnabled;
    bool? IProfileConfiguration.MethodMappingEnabled => ((IProfileExpressionInternal)this).MethodMappingEnabled;
    bool? IProfileConfiguration.FieldMappingEnabled => ((IProfileExpressionInternal)this).FieldMappingEnabled;
    IReadOnlyCollection<PropertyMapAction> IProfileConfiguration.AllPropertyMapActions => _allPropertyMapActions;
    IReadOnlyCollection<Action<TypeMap, IMappingExpression>> IProfileConfiguration.AllTypeMapActions => _allTypeMapActions;
    IReadOnlyCollection<string> IProfileConfiguration.GlobalIgnores => _globalIgnores;
    IReadOnlyCollection<MethodInfo> IProfileConfiguration.SourceExtensionMethods => _sourceExtensionMethods;
    IReadOnlyCollection<TypeMapConfiguration> IProfileConfiguration.TypeMapConfigs => _typeMapConfigs;
    IReadOnlyCollection<TypeMapConfiguration> IProfileConfiguration.OpenTypeMapConfigs => _openTypeMapConfigs;
    IReadOnlyCollection<ValueTransformerConfiguration> IProfileConfiguration.ValueTransformers => ValueTransformers;

    public IMappingExpression<TSource, TDestination> CreateMap<TSource, TDestination>() => CreateMap<TSource, TDestination>(MemberList.Destination);

    public IMappingExpression<TSource, TDestination> CreateMap<TSource, TDestination>(MemberList memberList) =>
        Add(new MappingExpression<TSource, TDestination>(memberList, projection: false));

    public IProjectionExpression<TSource, TDestination> CreateProjection<TSource, TDestination>() => CreateProjection<TSource, TDestination>(MemberList.Destination);

    public IProjectionExpression<TSource, TDestination> CreateProjection<TSource, TDestination>(MemberList memberList) =>
        Add(new MappingExpression<TSource, TDestination>(memberList, projection: true));

    public IMappingExpression CreateMap(Type sourceType, Type destinationType) => CreateMap(sourceType, destinationType, MemberList.Destination);

    public IMappingExpression CreateMap(Type sourceType, Type destinationType, MemberList memberList)
    {
        var map = Add(new MappingExpression(memberList, new(sourceType, destinationType)));
        if (map.Types.ContainsGenericParameters)
        {
            _openTypeMapConfigs.Add(map);
        }
        return map;
    }

    private TMap Add<TMap>(TMap map) where TMap : TypeMapConfiguration
    {
        _typeMapConfigs.Add(map);
        return map;
    }

    public void ForAllMaps(Action<TypeMap, IMappingExpression> configuration) => _allTypeMapActions.Add(configuration);

    public void ForAllPropertyMaps(Func<PropertyMap, bool> condition, Action<PropertyMap, IMemberConfigurationExpression> memberOptions) =>
        _allPropertyMapActions.Add(new(condition, memberOptions));

    public void DisableConstructorMapping() => _constructorMappingEnabled = false;
    public void ClearPrefixes() => _prefixes.Clear();
    public void RecognizePrefixes(params string[] prefixes) => _prefixes.AddMissing(prefixes);
    public void RecognizePostfixes(params string[] postfixes) => _postfixes.AddMissing(postfixes);
    public void RecognizeDestinationPrefixes(params string[] prefixes) => _prePostfixName.DestinationPrefixes.AddMissing(prefixes);
    public void RecognizeDestinationPostfixes(params string[] postfixes) => _prePostfixName.DestinationPostfixes.AddMissing(postfixes);
    public void AddGlobalIgnore(string propertyNameStartingWith) => _globalIgnores.Add(propertyNameStartingWith);
    public void RecognizeAlias(string original, string alias) => ReplaceMemberName(original, alias);

    public void ReplaceMemberName(string original, string newValue)
    {
        if (_replaceName == null)
        {
            _replaceName = new();
            _memberConfiguration.NameToMemberMappers.Add(_replaceName);
        }
        _replaceName.MemberNameReplacers.TryAdd(new MemberNameReplacer(original, newValue));
    }

    public void IncludeSourceExtensionMethods(Type type) => _sourceExtensionMethods.AddRange(
        type.GetMethods(Internal.TypeExtensions.StaticFlags).Where(method => method.Has<ExtensionAttribute>() && method.GetParameters().Length == 1));
}
