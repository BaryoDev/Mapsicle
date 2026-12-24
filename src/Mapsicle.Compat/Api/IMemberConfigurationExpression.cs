namespace AutoMapper;

/// <summary>Configures how one destination member is filled.</summary>
public interface IMemberConfigurationExpression<TSource, TDestination, TMember> : IProjectionMemberConfiguration<TSource, TDestination, TMember>
{
    /// <summary>Chooses the map from the runtime type of the value instead of the declared one.</summary>
    void MapAtRuntime();

    /// <summary>Uses a resolver created by the service constructor.</summary>
    void MapFrom<TValueResolver>() where TValueResolver : IValueResolver<TSource, TDestination, TMember>;

    /// <summary>Uses a resolver that is given one source member.</summary>
    void MapFrom<TValueResolver, TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember)
        where TValueResolver : IMemberValueResolver<TSource, TDestination, TSourceMember, TMember>;

    /// <inheritdoc cref="MapFrom{TValueResolver, TSourceMember}(Expression{Func{TSource, TSourceMember}})"/>
    void MapFrom<TValueResolver, TSourceMember>(string sourceMemberName)
        where TValueResolver : IMemberValueResolver<TSource, TDestination, TSourceMember, TMember>;

    /// <summary>Uses this resolver.</summary>
    void MapFrom(IValueResolver<TSource, TDestination, TMember> valueResolver);

    /// <summary>Uses this resolver, given one source member.</summary>
    void MapFrom<TSourceMember>(IMemberValueResolver<TSource, TDestination, TSourceMember, TMember> valueResolver, Expression<Func<TSource, TSourceMember>> sourceMember);

    /// <summary>Uses a function. ProjectTo cannot translate one.</summary>
    void MapFrom<TResult>(Func<TSource, TDestination, TResult> mappingFunction);

    /// <inheritdoc cref="MapFrom{TResult}(Func{TSource, TDestination, TResult})"/>
    void MapFrom<TResult>(Func<TSource, TDestination, TMember, TResult> mappingFunction);

    /// <inheritdoc cref="MapFrom{TResult}(Func{TSource, TDestination, TResult})"/>
    void MapFrom<TResult>(Func<TSource, TDestination, TMember, ResolutionContext, TResult> mappingFunction);

    /// <summary>Uses a source member named by path, such as "Customer.Name".</summary>
    void MapFrom(string sourceMembersPath);

    /// <summary>Members with a lower number are mapped first. Members without one come before all of them.</summary>
    void SetMappingOrder(int mappingOrder);

    /// <summary>Always replaces the member, even when mapping onto an existing object.</summary>
    void DoNotUseDestinationValue();

    /// <summary>Maps onto the value the member already holds.</summary>
    void UseDestinationValue();

    /// <summary>Assigns the member only when this holds. The value has already been resolved.</summary>
    void Condition(Func<TSource, TDestination, TMember, TMember, ResolutionContext, bool> condition);

    /// <inheritdoc cref="Condition(Func{TSource, TDestination, TMember, TMember, ResolutionContext, bool})"/>
    void Condition(Func<TSource, TDestination, TMember, TMember, bool> condition);

    /// <inheritdoc cref="Condition(Func{TSource, TDestination, TMember, TMember, ResolutionContext, bool})"/>
    void Condition(Func<TSource, TDestination, TMember, bool> condition);

    /// <inheritdoc cref="Condition(Func{TSource, TDestination, TMember, TMember, ResolutionContext, bool})"/>
    void Condition(Func<TSource, TDestination, bool> condition);

    /// <inheritdoc cref="Condition(Func{TSource, TDestination, TMember, TMember, ResolutionContext, bool})"/>
    void Condition(Func<TSource, bool> condition);

    /// <summary>Resolves and assigns the member only when this holds.</summary>
    void PreCondition(Func<TSource, bool> condition);

    /// <inheritdoc cref="PreCondition(Func{TSource, bool})"/>
    void PreCondition(Func<ResolutionContext, bool> condition);

    /// <inheritdoc cref="PreCondition(Func{TSource, bool})"/>
    void PreCondition(Func<TSource, ResolutionContext, bool> condition);

    /// <inheritdoc cref="PreCondition(Func{TSource, bool})"/>
    void PreCondition(Func<TSource, TDestination, ResolutionContext, bool> condition);

    /// <summary>The member being configured.</summary>
    MemberInfo DestinationMember { get; }

    /// <summary>Converts the matching source member with a converter created by the service constructor.</summary>
    void ConvertUsing<TValueConverter, TSourceMember>() where TValueConverter : IValueConverter<TSourceMember, TMember>;

    /// <summary>Converts a source member with a converter created by the service constructor.</summary>
    void ConvertUsing<TValueConverter, TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember) where TValueConverter : IValueConverter<TSourceMember, TMember>;

    /// <inheritdoc cref="ConvertUsing{TValueConverter, TSourceMember}(Expression{Func{TSource, TSourceMember}})"/>
    void ConvertUsing<TValueConverter, TSourceMember>(string sourceMemberName) where TValueConverter : IValueConverter<TSourceMember, TMember>;

    /// <summary>Converts the matching source member with this converter.</summary>
    void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter);

    /// <summary>Converts a source member with this converter.</summary>
    void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter, Expression<Func<TSource, TSourceMember>> sourceMember);

    /// <inheritdoc cref="ConvertUsing{TSourceMember}(IValueConverter{TSourceMember, TMember}, Expression{Func{TSource, TSourceMember}})"/>
    void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter, string sourceMemberName);
}

/// <summary>Configures how one destination member is filled when the types are only known at run time.</summary>
public interface IMemberConfigurationExpression : IMemberConfigurationExpression<object, object, object>
{
    /// <summary>Uses a resolver created by the service constructor.</summary>
    void MapFrom(Type valueResolverType);

    /// <summary>Uses a resolver that is given one source member.</summary>
    void MapFrom(Type valueResolverType, string sourceMemberName);

    /// <summary>Uses this resolver, given one source member.</summary>
    void MapFrom<TSource, TDestination, TSourceMember, TDestMember>(IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember> valueResolver, string sourceMemberName);

    /// <summary>Converts the matching source member with a converter created by the service constructor.</summary>
    void ConvertUsing(Type valueConverterType);

    /// <summary>Converts a source member with a converter created by the service constructor.</summary>
    void ConvertUsing(Type valueConverterType, string sourceMemberName);

    /// <summary>Converts a source member with this converter.</summary>
    void ConvertUsing<TSourceMember, TDestinationMember>(IValueConverter<TSourceMember, TDestinationMember> valueConverter, string sourceMemberName);
}

/// <summary>Member options that ProjectTo also honours.</summary>
public interface IProjectionMemberConfiguration<TSource, TDestination, TMember>
{
    /// <summary>The value to use when the source is null.</summary>
    void NullSubstitute(object nullSubstitute);

    /// <summary>Uses this expression as the source.</summary>
    void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> mapExpression);

    /// <summary>Leaves the member alone, and out of validation.</summary>
    void Ignore();

    /// <summary>Lets this member be set to null, whatever the profile says.</summary>
    void AllowNull();

    /// <summary>Gives this member an empty value rather than null, whatever the profile says.</summary>
    void DoNotAllowNull();

    /// <summary>Leaves the member out of ProjectTo unless the call names it.</summary>
    void ExplicitExpansion(bool value = true);

    /// <summary>Changes the mapped value.</summary>
    void AddTransform(Expression<Func<TMember, TMember>> transformer);
}

/// <summary>Converts one member value to another type, without knowing the objects it belongs to.</summary>
public interface IValueConverter<in TSourceMember, out TDestinationMember>
{
    TDestinationMember Convert(TSourceMember sourceMember, ResolutionContext context);
}

/// <summary>Works out the value of a destination member from the whole source object.</summary>
public interface IValueResolver<in TSource, in TDestination, TDestMember>
{
    TDestMember Resolve(TSource source, TDestination destination, TDestMember destMember, ResolutionContext context);
}

/// <summary>Works out the value of a destination member from the source object and one of its members.</summary>
public interface IMemberValueResolver<in TSource, in TDestination, in TSourceMember, TDestMember>
{
    TDestMember Resolve(TSource source, TDestination destination, TSourceMember sourceMember, TDestMember destMember, ResolutionContext context);
}
