namespace AutoMapper.Configuration;

/// <summary>The options typed and untyped maps have in common.</summary>
public abstract class MappingExpressionBase<TSource, TDestination, TMappingExpression>(MemberList memberList, TypePair types)
    : TypeMapConfiguration(memberList, types), IMappingExpressionBase<TSource, TDestination, TMappingExpression>
    where TMappingExpression : class, IMappingExpressionBase<TSource, TDestination, TMappingExpression>
{
    protected MappingExpressionBase(MemberList memberList) : this(memberList, new(typeof(TSource), typeof(TDestination))) { }

    private TMappingExpression Self => this as TMappingExpression;

    private TMappingExpression Then(Action<TypeMap> action)
    {
        TypeMapActions.Add(action);
        return Self;
    }

    public TMappingExpression MaxDepth(int depth) => Then(typeMap => typeMap.MaxDepth = depth);
    public TMappingExpression PreserveReferences() => Then(typeMap => typeMap.PreserveReferences = true);
    public TMappingExpression DisableCtorValidation() => Then(typeMap => typeMap.DisableConstructorValidation = true);
    public TMappingExpression ValidateMemberList(MemberList memberList) => Then(typeMap => typeMap.ConfiguredMemberList = memberList);
    public TMappingExpression IncludeAllDerived() => Then(typeMap => typeMap.IncludeAllDerivedTypes = true);
    public TMappingExpression ConstructUsingServiceLocator() => Then(typeMap => typeMap.ConstructUsingServiceLocator());

    public TMappingExpression ConstructUsing(Expression<Func<TSource, TDestination>> ctor) => Then(typeMap => typeMap.CustomCtorFunction = ctor);

    public TMappingExpression ConstructUsing(Func<TSource, ResolutionContext, TDestination> ctor)
    {
        Expression<Func<TSource, ResolutionContext, TDestination>> construct = (source, context) => ctor(source, context);
        return Then(typeMap => typeMap.CustomCtorFunction = construct);
    }

    public TMappingExpression AsProxy()
    {
        if (!DestinationType.IsInterface)
        {
            throw new InvalidOperationException("Only interfaces can be proxied. " + DestinationType);
        }
        return Then(typeMap => typeMap.AsProxy());
    }

    public void As(Type typeOverride)
    {
        if (typeOverride == DestinationType)
        {
            throw new InvalidOperationException("As must specify a derived type, not " + DestinationType);
        }
        typeOverride.CheckIsDerivedFrom(DestinationType);
        DestinationTypeOverride = typeOverride;
    }

    public TMappingExpression BeforeMap(Action<TSource, TDestination> beforeFunction) => RunBefore((source, destination, context) => beforeFunction(source, destination));
    public TMappingExpression BeforeMap(Action<TSource, TDestination, ResolutionContext> beforeFunction) => RunBefore((source, destination, context) => beforeFunction(source, destination, context));
    public TMappingExpression BeforeMap<TMappingAction>() where TMappingAction : IMappingAction<TSource, TDestination> => BeforeMap(RunAction<TMappingAction>);
    public TMappingExpression AfterMap(Action<TSource, TDestination> afterFunction) => RunAfter((source, destination, context) => afterFunction(source, destination));
    public TMappingExpression AfterMap(Action<TSource, TDestination, ResolutionContext> afterFunction) => RunAfter((source, destination, context) => afterFunction(source, destination, context));
    public TMappingExpression AfterMap<TMappingAction>() where TMappingAction : IMappingAction<TSource, TDestination> => AfterMap(RunAction<TMappingAction>);

    private TMappingExpression RunBefore(Expression<Action<TSource, TDestination, ResolutionContext>> action) => Then(typeMap => typeMap.AddBeforeMapAction(action));
    private TMappingExpression RunAfter(Expression<Action<TSource, TDestination, ResolutionContext>> action) => Then(typeMap => typeMap.AddAfterMapAction(action));

    private static void RunAction<TMappingAction>(TSource source, TDestination destination, ResolutionContext context) =>
        ((IMappingAction<TSource, TDestination>)context.CreateInstance(typeof(TMappingAction))).Process(source, destination, context);

    public TMappingExpression Include(Type derivedSourceType, Type derivedDestinationType)
    {
        IncludeCore(derivedSourceType, derivedDestinationType);
        return Self;
    }

    public TMappingExpression IncludeBase(Type sourceBase, Type destinationBase)
    {
        IncludeBaseCore(sourceBase, destinationBase);
        return Self;
    }

    public TMappingExpression ForSourceMember(string sourceMemberName, Action<ISourceMemberConfigurationExpression> memberOptions)
    {
        ForSourceMemberCore(sourceMemberName, memberOptions);
        return Self;
    }

    public TMappingExpression ForCtorParam(string ctorParamName, Action<ICtorParamConfigurationExpression<TSource>> paramOptions)
    {
        var parameter = new CtorParamConfigurationExpression<TSource, TDestination>(ctorParamName, SourceType);
        paramOptions(parameter);
        CtorParamConfigurations.Add(parameter);
        return Self;
    }

    public TMappingExpression IgnoreAllPropertiesWithAnInaccessibleSetter()
    {
        foreach (var property in WithoutPublicSetter(DestinationType))
        {
            IgnoreDestinationMember(property);
        }
        return Self;
    }

    public TMappingExpression IgnoreAllSourcePropertiesWithAnInaccessibleSetter()
    {
        foreach (var property in WithoutPublicSetter(SourceType))
        {
            ForSourceMemberCore(property, options => options.DoNotValidate());
        }
        return Self;
    }

    private static IEnumerable<PropertyInfo> WithoutPublicSetter(Type type) => type.GetRuntimeProperties().Where(property => property.GetSetMethod() == null);

    public void ConvertUsing(Type typeConverterType) => ConvertWith(typeMap => new ClassTypeConverter(typeConverterType,
        typeof(ITypeConverter<,>).MakeGenericType(typeMap.SourceType, typeMap.DestinationType)));

    public void ConvertUsing<TTypeConverter>() where TTypeConverter : ITypeConverter<TSource, TDestination> =>
        ConvertWith(_ => new ClassTypeConverter(typeof(TTypeConverter), typeof(ITypeConverter<TSource, TDestination>)));

    public void ConvertUsing(Expression<Func<TSource, TDestination>> mappingFunction) => ConvertWith(_ => new ExpressionTypeConverter(mappingFunction));
    public void ConvertUsing(ITypeConverter<TSource, TDestination> converter) => ConvertUsing(converter.Convert);
    public void ConvertUsing(Func<TSource, TDestination, TDestination> mappingFunction) => ConvertWithLambda((source, destination, context) => mappingFunction(source, destination));
    public void ConvertUsing(Func<TSource, TDestination, ResolutionContext, TDestination> mappingFunction) => ConvertWithLambda((source, destination, context) => mappingFunction(source, destination, context));

    private void ConvertWithLambda(Expression<Func<TSource, TDestination, ResolutionContext, TDestination>> lambda) => ConvertWith(_ => new LambdaTypeConverter(lambda));

    private void ConvertWith(Func<TypeMap, Execution.TypeConverter> create)
    {
        HasTypeConverter = true;
        TypeMapActions.Add(typeMap => typeMap.TypeConverter = create(typeMap));
    }
}
