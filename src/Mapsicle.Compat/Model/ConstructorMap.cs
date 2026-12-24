namespace AutoMapper;

/// <summary>The constructor chosen for a destination, and how its parameters are filled.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ConstructorMap
{
    private readonly List<ConstructorParameterMap> _parameters = [];
    private bool? _canResolve;

    public ConstructorInfo Ctor { get; private set; }
    public IReadOnlyCollection<ConstructorParameterMap> CtorParams => _parameters;

    /// <summary>Whether every parameter has a source.</summary>
    public bool CanResolve
    {
        get => _canResolve ??= _parameters.TrueForAll(parameter => parameter.IsMapped);
        set => _canResolve = value;
    }

    public ConstructorParameterMap this[string name] =>
        _parameters.Find(parameter => string.Equals(parameter.DestinationName, name, StringComparison.OrdinalIgnoreCase));

    public void Reset(ConstructorInfo ctor)
    {
        Ctor = ctor;
        _parameters.Clear();
        _canResolve = null;
    }

    public void AddParameter(ParameterInfo parameter, IEnumerable<MemberInfo> sourceMembers, TypeMap typeMap) =>
        _parameters.Add(new(typeMap, parameter, [.. sourceMembers]));

    /// <summary>Fills parameters without a source of their own from the same parameters of another map.</summary>
    public bool ApplyMap(TypeMap typeMap, IncludedMember includedMember = null)
    {
        if (typeMap.ConstructorMap is not { } other)
        {
            return false;
        }
        var applied = false;
        foreach (var parameter in _parameters)
        {
            if (other[parameter.DestinationName] is { IsMapped: true } inherited && inherited.DestinationType == parameter.DestinationType
                && parameter.ApplyMap(inherited, includedMember))
            {
                applied = true;
                _canResolve = null;
            }
        }
        return applied;
    }
}

/// <summary>How one constructor parameter is filled.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class ConstructorParameterMap : MemberMap
{
    public ConstructorParameterMap(TypeMap typeMap, ParameterInfo parameter, MemberInfo[] sourceMembers)
        : base(typeMap, parameter.ParameterType.IsByRef ? parameter.ParameterType.GetElementType() : parameter.ParameterType)
    {
        Parameter = parameter;
        SourceMembers = sourceMembers;
        if (sourceMembers.Length > 0)
        {
            MapByConvention(sourceMembers);
        }
    }

    public ParameterInfo Parameter { get; }
    public override string DestinationName => Parameter.Name;
    public override MemberInfo[] SourceMembers { get; set; }
    public override IncludedMember IncludedMember { get; protected set; }
    public override bool? ExplicitExpansion { get; set; }

    /// <summary>The declared default of an optional parameter, otherwise the default of its type.</summary>
    public Expression DefaultValue() => Parameter.IsOptional ? ObjectFactory.DefaultOf(Parameter) : Expression.Default(DestinationType);

    public override string ToString() => $"{Parameter.Member}, parameter {DestinationName}";

    public bool ApplyMap(ConstructorParameterMap inheritedParameterMap, IncludedMember includedMember)
    {
        if (includedMember != null && IsMapped)
        {
            return false;
        }
        ExplicitExpansion ??= inheritedParameterMap.ExplicitExpansion;
        if (!ApplyInheritedMap(inheritedParameterMap))
        {
            return false;
        }
        IncludedMember = includedMember?.Chain(inheritedParameterMap.IncludedMember);
        return true;
    }
}
