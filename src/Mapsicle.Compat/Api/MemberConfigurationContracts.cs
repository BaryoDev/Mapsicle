namespace AutoMapper.Configuration;

/// <summary>Configures how one constructor parameter is filled.</summary>
public interface ICtorParamConfigurationExpression
{
    /// <summary>Uses a source member named by path.</summary>
    void MapFrom(string sourceMembersPath);

    /// <summary>Leaves the parameter at its default in ProjectTo unless the call names it.</summary>
    void ExplicitExpansion(bool value = true);
}

/// <inheritdoc cref="ICtorParamConfigurationExpression"/>
public interface ICtorParamConfigurationExpression<TSource> : ICtorParamConfigurationExpression
{
    /// <summary>Uses this expression as the source.</summary>
    void MapFrom<TMember>(Expression<Func<TSource, TMember>> sourceMember);

    /// <summary>Uses a function. ProjectTo cannot translate one.</summary>
    void MapFrom<TMember>(Func<TSource, ResolutionContext, TMember> resolver);
}

/// <summary>Configures a member of a child object of the destination.</summary>
public interface IPathConfigurationExpression<TSource, TDestination, TMember>
{
    /// <summary>Uses this expression as the source.</summary>
    void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember);

    /// <summary>Leaves the member alone.</summary>
    void Ignore();

    /// <summary>Assigns the member only when this holds.</summary>
    void Condition(Func<ConditionParameters<TSource, TDestination, TMember>, bool> condition);
}

public readonly record struct ConditionParameters<TSource, TDestination, TMember>(TSource Source, TDestination Destination, TMember SourceMember,
    TMember DestinationMember, ResolutionContext Context);

/// <summary>Configures a source member, for validation.</summary>
public interface ISourceMemberConfigurationExpression
{
    /// <summary>Does not report the member as unused.</summary>
    void DoNotValidate();
}

/// <summary>Implemented by attributes that configure the destination member they are placed on.</summary>
public interface IMemberConfigurationProvider
{
    void ApplyConfiguration(IMemberConfigurationExpression memberConfigurationExpression);
}

public interface ICtorParameterConfiguration
{
    string CtorParamName { get; }
    void Configure(TypeMap typeMap);
}

public interface ISourceMemberConfiguration
{
    void Configure(TypeMap typeMap);
}

public interface IPropertyMapConfiguration
{
    void Configure(TypeMap typeMap);
    MemberInfo DestinationMember { get; }
    LambdaExpression SourceExpression { get; }
    LambdaExpression GetDestinationExpression();
    IPropertyMapConfiguration Reverse();
#if NETSTANDARD2_0
    bool Ignored { get; }
#else
    bool Ignored => false;
#endif
}
