namespace AutoMapper;

/// <summary>How one destination member, constructor parameter or path is filled.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class MemberMap : IValueResolver
{
    /// <summary>
    /// Stands for a member of a type that has no map, such as one filled from a dictionary. Being
    /// a member, a null source replaces what is there instead of leaving it.
    /// </summary>
    internal static readonly MemberMap Detached = new(null, null);

    private protected Type _sourceType;

    protected MemberMap(TypeMap typeMap, Type destinationType) => (TypeMap, DestinationType) = (typeMap, destinationType);

    public TypeMap TypeMap { get; protected set; }
    public Type DestinationType { get; protected set; }
    public ProfileMap Profile => TypeMap?.Profile;
    public virtual string DestinationName => default;

    /// <summary>The type of the resolved value. The destination type when nothing resolves it.</summary>
    public virtual Type SourceType => _sourceType ??= Resolver?.ResolvedType ?? DestinationType;

    /// <summary>The members found by convention, read one from another.</summary>
    public virtual MemberInfo[] SourceMembers { get => []; set { } }

    public IValueResolver Resolver { get; protected set; }
    public LambdaExpression CustomMapExpression => Resolver?.ProjectToExpression;

    /// <summary>Whether the source was configured rather than found by convention.</summary>
    public bool IsResolveConfigured => Resolver != null && Resolver != this;

    public bool CanResolveValue => !Ignored && Resolver != null;
    public bool IsMapped => Ignored || Resolver != null;
    public MemberInfo SourceMember => Resolver?.GetSourceMember(this);
    public string GetSourceMemberName() => Resolver?.SourceMemberName ?? SourceMember?.Name;

    public virtual IncludedMember IncludedMember { get => default; protected set { } }
    public virtual bool Ignored { get => default; set { } }
    public virtual bool? ExplicitExpansion { get => default; set { } }
    public virtual bool Inline { get; set; } = true;
    public virtual bool? AllowNull { get => null; set { } }
    public virtual bool CanBeSet => true;
    public virtual bool? UseDestinationValue { get => default; set { } }
    public virtual object NullSubstitute { get => default; set { } }
    public virtual LambdaExpression PreCondition { get => default; set { } }
    public virtual LambdaExpression Condition { get => default; set { } }
    public virtual IReadOnlyCollection<ValueTransformerConfiguration> ValueTransformers => [];

    public bool MustUseDestination => UseDestinationValue is true || !CanBeSet;
    public bool AllowsNullDestinationValues => Profile?.AllowsNullDestinationValuesFor(this) ?? true;

    public virtual TypePair Types() => new(SourceType, DestinationType);
    public override string ToString() => DestinationName;

    public void MapFrom(LambdaExpression lambda) => SetResolver(new ExpressionResolver(lambda));

    public void MapFrom(string sourceMembersPath, MemberInfo[] members)
    {
        var sourceType = TypeMap.SourceType;
        // The path was found on the open type. A closed map reads the members of the closed one.
        var needsClosing = !sourceType.ContainsGenericParameters && members[0].DeclaringType.ContainsGenericParameters;
        SetResolver(new MemberPathResolver(needsClosing ? ReflectionHelper.GetMemberPath(sourceType, sourceMembersPath, TypeMap) : members));
    }

    /// <summary>Sets how the value is found, which also undoes Ignore.</summary>
    public void SetResolver(IValueResolver resolver)
    {
        Resolver = resolver;
        _sourceType = resolver.ResolvedType;
        Ignored = false;
    }

    public void MapByConvention(MemberInfo[] sourceMembers)
    {
        SourceMembers = sourceMembers;
        Resolver = this;
    }

    public Expression ChainSourceMembers(Expression source) => SourceMembers.Read(source);

    internal Expression ReadSourceMembers(Expression source, Expression fallback) => ReadPath(SourceMembers, source, fallback);

    internal Expression ReadPath(MemberInfo[] members, Expression source, Expression fallback) =>
        members.Read(source).NullSafe(fallback, DestinationType, rootCanBeNull: IncludedMember != null);

    /// <summary>The configured value where the source is null.</summary>
    internal Expression SubstituteNull(Expression value) => Expression.Coalesce(value, Expression.Constant(NullSubstitute).To(value.Type));

    /// <summary>Applies the value transformers of the member, then the map, then the profile.</summary>
    internal Expression Transform(Expression value)
    {
        foreach (var transformer in ValueTransformers.Concat(TypeMap.ValueTransformers).Concat(Profile.ValueTransformers))
        {
            if (transformer.IsMatch(this))
            {
                value = transformer.TransformerExpression.Inline(value.To(transformer.ValueType)).To(DestinationType);
            }
        }
        return value;
    }

    /// <summary>Takes the inherited source unless this member has one of its own.</summary>
    protected bool ApplyInheritedMap(MemberMap inheritedMap)
    {
        if (Ignored || IsResolveConfigured)
        {
            return false;
        }
        if (inheritedMap.Ignored)
        {
            Ignored = true;
            return true;
        }
        if (inheritedMap.IsResolveConfigured)
        {
            _sourceType = inheritedMap._sourceType;
            Resolver = inheritedMap.Resolver.CloseFor(TypeMap);
            return true;
        }
        if (Resolver == null)
        {
            _sourceType = inheritedMap._sourceType;
            MapByConvention(inheritedMap.SourceMembers);
            return true;
        }
        return false;
    }

    Expression IValueResolver.GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember) =>
        ReadSourceMembers(source, destinationMember);
    MemberInfo IValueResolver.GetSourceMember(MemberMap memberMap) => SourceMembers[0];
    Type IValueResolver.ResolvedType => SourceMembers[SourceMembers.Length - 1].GetMemberType();
#if NETSTANDARD2_0
    string IValueResolver.SourceMemberName => null;
    LambdaExpression IValueResolver.ProjectToExpression => null;
#endif
}

/// <summary>How a destination property or field is filled.</summary>
[DebuggerDisplay("{DestinationMember.Name}")]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class PropertyMap : MemberMap
{
    private readonly List<ValueTransformerConfiguration> _valueTransformers = [];

    public PropertyMap(MemberInfo destinationMember, Type destinationMemberType, TypeMap typeMap) : base(typeMap, destinationMemberType) =>
        DestinationMember = destinationMember;

    /// <summary>Copies a member of an inherited map.</summary>
    public PropertyMap(PropertyMap inheritedMappedProperty, TypeMap typeMap) : base(typeMap, inheritedMappedProperty.DestinationType)
    {
        DestinationMember = inheritedMappedProperty.DestinationMember;
        if (DestinationMember.DeclaringType.ContainsGenericParameters)
        {
            DestinationMember = typeMap.DestinationSetters.Single(member => member.Name == DestinationMember.Name);
        }
        if (DestinationType.ContainsGenericParameters)
        {
            DestinationType = DestinationMember.GetMemberType();
        }
        ApplyInheritedPropertyMap(inheritedMappedProperty);
    }

    /// <summary>Copies a member of the map of an included child object.</summary>
    public PropertyMap(PropertyMap includedMemberMap, TypeMap typeMap, IncludedMember includedMember) : this(includedMemberMap, typeMap) =>
        IncludedMember = includedMember.Chain(includedMemberMap.IncludedMember);

    public MemberInfo DestinationMember { get; }
    public override string DestinationName => DestinationMember?.Name;
    public override bool CanBeSet => DestinationMember.CanBeSet();
    public override MemberInfo[] SourceMembers { get; set; } = [];
    public override bool Ignored { get; set; }
    public override IncludedMember IncludedMember { get; protected set; }
    public override bool? AllowNull { get; set; }
    public int? MappingOrder { get; set; }
    public override bool? ExplicitExpansion { get; set; }
    public override bool? UseDestinationValue { get; set; }
    public override object NullSubstitute { get; set; }
    public override LambdaExpression PreCondition { get; set; }
    public override LambdaExpression Condition { get; set; }
    public override IReadOnlyCollection<ValueTransformerConfiguration> ValueTransformers => _valueTransformers;

    public void AddValueTransformation(ValueTransformerConfiguration config) => _valueTransformers.Add(config);

    /// <summary>Takes from the inherited member whatever this one does not set.</summary>
    public void ApplyInheritedPropertyMap(PropertyMap inheritedMap)
    {
        ApplyInheritedMap(inheritedMap);
        if (Ignored)
        {
            return;
        }
        AllowNull ??= inheritedMap.AllowNull;
        Condition ??= inheritedMap.Condition;
        PreCondition ??= inheritedMap.PreCondition;
        NullSubstitute ??= inheritedMap.NullSubstitute;
        MappingOrder ??= inheritedMap.MappingOrder;
        UseDestinationValue ??= inheritedMap.UseDestinationValue;
        ExplicitExpansion ??= inheritedMap.ExplicitExpansion;
        _valueTransformers.InsertRange(0, inheritedMap._valueTransformers);
    }
}

/// <summary>How a member of a child object of the destination is filled.</summary>
[DebuggerDisplay("{DestinationExpression}")]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class PathMap(LambdaExpression destinationExpression, MemberPath memberPath, TypeMap typeMap) : MemberMap(typeMap, memberPath.Last.GetMemberType())
{
    public PathMap(PathMap pathMap, TypeMap typeMap, IncludedMember includedMember) : this(pathMap.DestinationExpression, pathMap.MemberPath, typeMap)
    {
        IncludedMember = includedMember.Chain(pathMap.IncludedMember);
        Resolver = pathMap.Resolver;
        Condition = pathMap.Condition;
        Ignored = pathMap.Ignored;
    }

    public LambdaExpression DestinationExpression { get; } = destinationExpression;
    public MemberPath MemberPath { get; } = memberPath;
    public override Type SourceType => Resolver.ResolvedType;
    public override string DestinationName => MemberPath.ToString();
    public override bool CanBeSet => MemberPath.Last.CanBeSet();
    public override bool Ignored { get; set; }
    public override IncludedMember IncludedMember { get; protected set; }
    public override LambdaExpression Condition { get; set; }
}

/// <summary>A child object of the source whose map also fills the destination.</summary>
/// <param name="TypeMap">The map from the child object.</param>
/// <param name="MemberExpression">Reads the child object from the source, for Map.</param>
/// <param name="Variable">Holds the child object while the destination is filled.</param>
/// <param name="ProjectToCustomSource">Reads the child object from the source, for ProjectTo.</param>
[EditorBrowsable(EditorBrowsableState.Never)]
[DebuggerDisplay("{MemberExpression}, {TypeMap}")]
public sealed record IncludedMember(TypeMap TypeMap, LambdaExpression MemberExpression, ParameterExpression Variable, LambdaExpression ProjectToCustomSource)
{
    public IncludedMember(TypeMap typeMap, LambdaExpression memberExpression) : this(typeMap, memberExpression,
        Expression.Variable(memberExpression.Body.Type, string.Concat(memberExpression.GetMembersChain().Select(member => member.Name))), memberExpression)
    {
    }

    /// <summary>The child object of this child object, seen from the outer source.</summary>
    public IncludedMember Chain(IncludedMember other, IGlobalConfiguration configuration = null) => other == null ? this :
        new(other.TypeMap, Expression.Lambda(FromVariable(other.MemberExpression).NullSafe(rootCanBeNull: true), other.MemberExpression.Parameters),
            other.Variable, Chain(ProjectToCustomSource, other.ProjectToCustomSource));

    public static LambdaExpression Chain(LambdaExpression customSource, LambdaExpression lambda) =>
        Expression.Lambda(lambda.Inline(customSource.Body), customSource.Parameters);

    /// <summary>Makes a lambda written for the child object read it from <see cref="Variable"/>.</summary>
    public LambdaExpression Chain(LambdaExpression lambda) => Expression.Lambda(FromVariable(lambda), lambda.Parameters);

    private Expression FromVariable(LambdaExpression lambda) => lambda.Inline(Variable);

    public bool Equals(IncludedMember other) => TypeMap == other?.TypeMap;
    public override int GetHashCode() => TypeMap.GetHashCode();
}
