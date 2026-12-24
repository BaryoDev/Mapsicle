namespace AutoMapper.Configuration;

/// <summary>A map between types known at run time.</summary>
public sealed class MappingExpression(MemberList memberList, TypePair types) : MappingExpressionBase<object, object, IMappingExpression>(memberList, types), IMappingExpression
{
    public MappingExpression(TypeMap typeMap) : this(typeMap.ConfiguredMemberList, typeMap.Types) => Projection = typeMap.Projection;

    public string[] IncludedMembersNames { get; internal set; } = [];

    public IMappingExpression ReverseMap()
    {
        var reverseMap = new MappingExpression(MemberList.None, Types.Reverse()) { IsReverseMap = true };
        ReverseMapCore(reverseMap);
        reverseMap.IncludeMembers([.. MapToSourceMembers().Select(member => member.DestinationMember.Name)]);
        foreach (var name in IncludedMembersNames)
        {
            reverseMap.ForMember(name, options => options.MapFrom(source => source));
        }
        return reverseMap;
    }

    public IMappingExpression IncludeMembers(params string[] memberNames)
    {
        foreach (var name in memberNames)
        {
            SourceType.GetFieldOrProperty(name);
        }
        IncludedMembersNames = memberNames;
        TypeMapActions.Add(typeMap => typeMap.IncludedMembersNames = memberNames);
        return this;
    }

    public void ForAllMembers(Action<IMemberConfigurationExpression> memberOptions) => TypeMapActions.Add(typeMap =>
    {
        foreach (var member in typeMap.DestinationSetters)
        {
            ForMember(member, memberOptions);
        }
    });

    public void ForAllOtherMembers(Action<IMemberConfigurationExpression> memberOptions) => TypeMapActions.Add(typeMap =>
    {
        foreach (var member in typeMap.DestinationSetters.Where(member => GetDestinationMemberConfiguration(member) == null).ToArray())
        {
            ForMember(member, memberOptions);
        }
    });

    public IMappingExpression ForMember(string name, Action<IMemberConfigurationExpression> memberOptions)
    {
        ForMember(DestinationType.GetFieldOrProperty(name), memberOptions);
        return this;
    }

    internal void ForMember(MemberInfo destinationMember, Action<IMemberConfigurationExpression> memberOptions)
    {
        var expression = new MemberConfigurationExpression(destinationMember, SourceType);
        MemberConfigurations.Add(expression);
        memberOptions(expression);
    }

    protected override void IgnoreDestinationMember(MemberInfo property, bool ignorePaths = true) => ForMember(property, options => options.Ignore());
}

/// <summary>A map, or a projection, between two types.</summary>
public class MappingExpression<TSource, TDestination> : MappingExpressionBase<TSource, TDestination, IMappingExpression<TSource, TDestination>>,
    IMappingExpression<TSource, TDestination>, IProjectionExpression<TSource, TDestination>
{
    public MappingExpression(MemberList memberList, bool projection) : base(memberList) => Projection = projection;

    public MappingExpression(MemberList memberList, TypePair types) : base(memberList, types) { }

    public IMappingExpression<TSource, TDestination> ForMember<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberConfigurationExpression<TSource, TDestination, TMember>> memberOptions) =>
        ForDestinationMember(ReflectionHelper.FindProperty(destinationMember), memberOptions);

    public IMappingExpression<TSource, TDestination> ForMember(string name, Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions) =>
        ForDestinationMember(DestinationType.GetFieldOrProperty(name), memberOptions);

    public void ForAllMembers(Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions) => TypeMapActions.Add(typeMap =>
    {
        foreach (var member in typeMap.DestinationSetters)
        {
            ForDestinationMember(member, memberOptions);
        }
    });

    public void ForAllOtherMembers(Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions) => TypeMapActions.Add(typeMap =>
    {
        foreach (var member in typeMap.DestinationSetters.Where(member => GetDestinationMemberConfiguration(member) == null).ToArray())
        {
            ForDestinationMember(member, memberOptions);
        }
    });

    public IMappingExpression<TSource, TDestination> ForPath<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IPathConfigurationExpression<TSource, TDestination, TMember>> memberOptions)
    {
        if (!destinationMember.IsMemberPath(out _))
        {
            throw new ArgumentOutOfRangeException(nameof(destinationMember), "Only member accesses are allowed. " + destinationMember);
        }
        var path = new PathConfigurationExpression<TSource, TDestination, TMember>(destinationMember, new(destinationMember.GetMembersChain()));
        // The child object is filled by its paths, so convention must not map it as a whole as well.
        if (GetDestinationMemberConfiguration(path.MemberPath.First) == null)
        {
            IgnoreDestinationMember(path.MemberPath.First, ignorePaths: false);
        }
        MemberConfigurations.Add(path);
        memberOptions(path);
        return this;
    }

    public IMappingExpression<TSource, TDestination> IncludeMembers(params Expression<Func<TSource, object>>[] memberExpressions)
    {
        IncludeMembersCore(Array.ConvertAll<Expression<Func<TSource, object>>, LambdaExpression>(memberExpressions, WithoutObjectCast));
        return this;

        static LambdaExpression WithoutObjectCast(Expression<Func<TSource, object>> lambda) =>
            lambda.Body is UnaryExpression { NodeType: ExpressionType.Convert } cast && cast.Type == typeof(object)
                ? Expression.Lambda(cast.Operand, lambda.Parameters)
                : lambda;
    }

    private void IncludeMembersCore(LambdaExpression[] memberExpressions) => TypeMapActions.Add(typeMap => typeMap.IncludedMembers = memberExpressions);

    public IMappingExpression<TSource, TDestination> Include<TOtherSource, TOtherDestination>()
        where TOtherSource : TSource where TOtherDestination : TDestination => Include(typeof(TOtherSource), typeof(TOtherDestination));

    public IMappingExpression<TSource, TDestination> IncludeBase<TSourceBase, TDestinationBase>() => IncludeBase(typeof(TSourceBase), typeof(TDestinationBase));

    public IMappingExpression<TSource, TDestination> ForSourceMember(Expression<Func<TSource, object>> sourceMember, Action<ISourceMemberConfigurationExpression> memberOptions)
    {
        ForSourceMemberCore(ReflectionHelper.FindProperty(sourceMember), memberOptions);
        return this;
    }

    public void As<T>() where T : TDestination => As(typeof(T));

    public IMappingExpression<TSource, TDestination> AddTransform<TValue>(Expression<Func<TValue, TValue>> transformer)
    {
        ValueTransformers.Add(transformer);
        return this;
    }

    public IMappingExpression<TDestination, TSource> ReverseMap()
    {
        var reverseMap = new MappingExpression<TDestination, TSource>(MemberList.None, Types.Reverse()) { IsReverseMap = true };
        ReverseMapCore(reverseMap);
        reverseMap.IncludeMembersCore([.. MapToSourceMembers().Select(member => member.GetDestinationExpression())]);
        return reverseMap;
    }

    protected override void IgnoreDestinationMember(MemberInfo property, bool ignorePaths = true) =>
        ForDestinationMember<object>(property, options => options.Ignore(ignorePaths));

    private MappingExpression<TSource, TDestination> ForDestinationMember<TMember>(MemberInfo destinationMember,
        Action<MemberConfigurationExpression<TSource, TDestination, TMember>> memberOptions)
    {
        var expression = new MemberConfigurationExpression<TSource, TDestination, TMember>(destinationMember, SourceType);
        MemberConfigurations.Add(expression);
        memberOptions(expression);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpression<TSource, TDestination>.ForMember<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IProjectionMemberConfiguration<TSource, TDestination, TMember>> memberOptions)
    {
        ForMember(destinationMember, memberOptions);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpression<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.AddTransform<TValue>(
        Expression<Func<TValue, TValue>> transformer)
    {
        AddTransform(transformer);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpression<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.IncludeMembers(
        params Expression<Func<TSource, object>>[] memberExpressions)
    {
        IncludeMembers(memberExpressions);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpressionBase<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.MaxDepth(int depth)
    {
        MaxDepth(depth);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpressionBase<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.ValidateMemberList(MemberList memberList)
    {
        ValidateMemberList(memberList);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpressionBase<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.ConstructUsing(
        Expression<Func<TSource, TDestination>> ctor)
    {
        ConstructUsing(ctor);
        return this;
    }

    IProjectionExpression<TSource, TDestination> IProjectionExpressionBase<TSource, TDestination, IProjectionExpression<TSource, TDestination>>.ForCtorParam(
        string ctorParamName, Action<ICtorParamConfigurationExpression<TSource>> paramOptions)
    {
        ForCtorParam(ctorParamName, paramOptions);
        return this;
    }
}
