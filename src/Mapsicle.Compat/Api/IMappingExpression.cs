using AutoMapper.Features;

namespace AutoMapper;

/// <summary>Options shared by maps and projections.</summary>
public interface IProjectionExpressionBase<TSource, TDestination, out TMappingExpression>
    where TMappingExpression : IProjectionExpressionBase<TSource, TDestination, TMappingExpression>
{
    Features<IMappingFeature> Features { get; }

    /// <summary>Stops following a self referencing map after this many levels.</summary>
    TMappingExpression MaxDepth(int depth);

    /// <summary>Changes applied to every value of a type mapped by this map.</summary>
    List<ValueTransformerConfiguration> ValueTransformers { get; }

    /// <summary>Names the side validation checks.</summary>
    TMappingExpression ValidateMemberList(MemberList memberList);

    /// <summary>Creates the destination with this expression.</summary>
    TMappingExpression ConstructUsing(Expression<Func<TSource, TDestination>> ctor);

    /// <summary>Configures one constructor parameter.</summary>
    TMappingExpression ForCtorParam(string ctorParamName, Action<ICtorParamConfigurationExpression<TSource>> paramOptions);

    /// <summary>Replaces the whole map with an expression, which ProjectTo can also use.</summary>
    void ConvertUsing(Expression<Func<TSource, TDestination>> mappingExpression);
}

/// <summary>Options shared by typed and untyped maps.</summary>
public interface IMappingExpressionBase<TSource, TDestination, out TMappingExpression> : IProjectionExpressionBase<TSource, TDestination, TMappingExpression>
    where TMappingExpression : IMappingExpressionBase<TSource, TDestination, TMappingExpression>
{
    /// <summary>Does not check that the destination can be constructed.</summary>
    TMappingExpression DisableCtorValidation();

    /// <summary>Creates the destination with the service constructor.</summary>
    TMappingExpression ConstructUsingServiceLocator();

    /// <summary>Maps each source object once per call, so shared and circular references keep their shape.</summary>
    TMappingExpression PreserveReferences();

    /// <summary>Runs before members are mapped.</summary>
    TMappingExpression BeforeMap(Action<TSource, TDestination> beforeFunction);

    /// <inheritdoc cref="BeforeMap(Action{TSource, TDestination})"/>
    TMappingExpression BeforeMap(Action<TSource, TDestination, ResolutionContext> beforeFunction);

    /// <inheritdoc cref="BeforeMap(Action{TSource, TDestination})"/>
    TMappingExpression BeforeMap<TMappingAction>() where TMappingAction : IMappingAction<TSource, TDestination>;

    /// <summary>Runs after members are mapped.</summary>
    TMappingExpression AfterMap(Action<TSource, TDestination> afterFunction);

    /// <inheritdoc cref="AfterMap(Action{TSource, TDestination})"/>
    TMappingExpression AfterMap(Action<TSource, TDestination, ResolutionContext> afterFunction);

    /// <inheritdoc cref="AfterMap(Action{TSource, TDestination})"/>
    TMappingExpression AfterMap<TMappingAction>() where TMappingAction : IMappingAction<TSource, TDestination>;

    /// <summary>Uses the map of a derived pair whenever one exists.</summary>
    TMappingExpression IncludeAllDerived();

    /// <summary>Uses the map of this derived pair when the source is of the derived type.</summary>
    TMappingExpression Include(Type derivedSourceType, Type derivedDestinationType);

    /// <summary>Inherits configuration from the map of a base pair.</summary>
    TMappingExpression IncludeBase(Type sourceBase, Type destinationBase);

    /// <summary>Configures a source member, for validation.</summary>
    TMappingExpression ForSourceMember(string sourceMemberName, Action<ISourceMemberConfigurationExpression> memberOptions);

    /// <summary>Ignores destination properties without a public setter.</summary>
    TMappingExpression IgnoreAllPropertiesWithAnInaccessibleSetter();

    /// <summary>Does not validate source properties without a public setter.</summary>
    TMappingExpression IgnoreAllSourcePropertiesWithAnInaccessibleSetter();

    /// <summary>Creates the destination with this function.</summary>
    TMappingExpression ConstructUsing(Func<TSource, ResolutionContext, TDestination> ctor);

    /// <summary>Uses the map to a derived destination instead of this one.</summary>
    void As(Type typeOverride);

    /// <summary>Creates a class at run time to stand for a destination interface.</summary>
    TMappingExpression AsProxy();

    /// <summary>Replaces the whole map with a converter created by the service constructor.</summary>
    void ConvertUsing(Type typeConverterType);

    /// <summary>Replaces the whole map with a function of the source and the existing destination.</summary>
    void ConvertUsing(Func<TSource, TDestination, TDestination> mappingFunction);

    /// <summary>Replaces the whole map with a function.</summary>
    void ConvertUsing(Func<TSource, TDestination, ResolutionContext, TDestination> mappingFunction);

    /// <summary>Replaces the whole map with a converter.</summary>
    void ConvertUsing(ITypeConverter<TSource, TDestination> converter);

    /// <summary>Replaces the whole map with a converter created by the service constructor.</summary>
    void ConvertUsing<TTypeConverter>() where TTypeConverter : ITypeConverter<TSource, TDestination>;
}

/// <summary>Configures a map between types known at run time.</summary>
public interface IMappingExpression : IMappingExpressionBase<object, object, IMappingExpression>
{
    /// <summary>Also fills the destination from these child objects of the source.</summary>
    IMappingExpression IncludeMembers(params string[] memberNames);

    /// <summary>Adds the map the other way round.</summary>
    IMappingExpression ReverseMap();

    /// <summary>Configures every destination member.</summary>
    void ForAllMembers(Action<IMemberConfigurationExpression> memberOptions);

    /// <summary>Configures every destination member not configured by name.</summary>
    void ForAllOtherMembers(Action<IMemberConfigurationExpression> memberOptions);

    /// <summary>Configures one destination member.</summary>
    IMappingExpression ForMember(string name, Action<IMemberConfigurationExpression> memberOptions);
}

/// <summary>Configures a map.</summary>
public interface IMappingExpression<TSource, TDestination> : IMappingExpressionBase<TSource, TDestination, IMappingExpression<TSource, TDestination>>,
    IProjectionExpression<TSource, TDestination, IMappingExpression<TSource, TDestination>>
{
    /// <summary>Configures a member of a child object of the destination.</summary>
    IMappingExpression<TSource, TDestination> ForPath<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IPathConfigurationExpression<TSource, TDestination, TMember>> memberOptions);

    /// <summary>Configures one destination member.</summary>
    IMappingExpression<TSource, TDestination> ForMember<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberConfigurationExpression<TSource, TDestination, TMember>> memberOptions);

    /// <summary>Configures one destination member, by name.</summary>
    IMappingExpression<TSource, TDestination> ForMember(string name, Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions);

    /// <summary>Configures every destination member.</summary>
    void ForAllMembers(Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions);

    /// <summary>Configures every destination member not configured by name.</summary>
    void ForAllOtherMembers(Action<IMemberConfigurationExpression<TSource, TDestination, object>> memberOptions);

    /// <summary>Uses the map of this derived pair when the source is of the derived type.</summary>
    IMappingExpression<TSource, TDestination> Include<TOtherSource, TOtherDestination>() where TOtherSource : TSource where TOtherDestination : TDestination;

    /// <summary>Inherits configuration from the map of a base pair.</summary>
    IMappingExpression<TSource, TDestination> IncludeBase<TSourceBase, TDestinationBase>();

    /// <summary>Configures a source member, for validation.</summary>
    IMappingExpression<TSource, TDestination> ForSourceMember(Expression<Func<TSource, object>> sourceMember,
        Action<ISourceMemberConfigurationExpression> memberOptions);

    /// <summary>Adds the map the other way round.</summary>
    IMappingExpression<TDestination, TSource> ReverseMap();

    /// <summary>Uses the map to a derived destination instead of this one.</summary>
    void As<T>() where T : TDestination;
}

/// <summary>Options shared by typed maps and projections.</summary>
public interface IProjectionExpression<TSource, TDestination, TMappingExpression> : IProjectionExpressionBase<TSource, TDestination, TMappingExpression>
    where TMappingExpression : IProjectionExpressionBase<TSource, TDestination, TMappingExpression>
{
    /// <summary>Changes every value of a type mapped by this map.</summary>
    TMappingExpression AddTransform<TValue>(Expression<Func<TValue, TValue>> transformer);

    /// <summary>Also fills the destination from these child objects of the source.</summary>
    TMappingExpression IncludeMembers(params Expression<Func<TSource, object>>[] memberExpressions);
}

/// <summary>Configures a map used only by ProjectTo.</summary>
public interface IProjectionExpression<TSource, TDestination> : IProjectionExpression<TSource, TDestination, IProjectionExpression<TSource, TDestination>>
{
    /// <summary>Configures one destination member.</summary>
    IProjectionExpression<TSource, TDestination> ForMember<TMember>(Expression<Func<TDestination, TMember>> destinationMember,
        Action<IProjectionMemberConfiguration<TSource, TDestination, TMember>> memberOptions);
}

/// <summary>A step to run before or after a map, created by the service constructor.</summary>
public interface IMappingAction<in TSource, in TDestination>
{
    void Process(TSource source, TDestination destination, ResolutionContext context);
}

/// <summary>Replaces the whole map of a pair.</summary>
public interface ITypeConverter<in TSource, TDestination>
{
    TDestination Convert(TSource source, TDestination destination, ResolutionContext context);
}
