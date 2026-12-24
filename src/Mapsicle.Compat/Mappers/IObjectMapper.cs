namespace AutoMapper.Internal.Mappers;

/// <summary>Maps pairs of types that have no map of their own.</summary>
public interface IObjectMapper
{
    bool IsMatch(TypePair context);

    /// <summary>The expression that maps the source, which is never null, onto the destination, which can be.</summary>
    Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression);

#if !NETSTANDARD2_0
    /// <summary>The pair the items or the underlying value have, so validation can go on to check it.</summary>
    TypePair? GetAssociatedTypes(TypePair initialTypes) => null;
#endif
}

/// <summary>A mapper of something containing values that are mapped too, as versions 9 to 11 declared it.</summary>
public interface IObjectMapperInfo : IObjectMapper
{
#if NETSTANDARD2_0
    TypePair GetAssociatedTypes(TypePair initialTypes);
#else
    new TypePair GetAssociatedTypes(TypePair initialTypes);
    TypePair? IObjectMapper.GetAssociatedTypes(TypePair initialTypes) => GetAssociatedTypes(initialTypes);
#endif
}

/// <summary>A mapper written as a method rather than an expression.</summary>
public abstract class ObjectMapper<TSource, TDestination> : IObjectMapper
{
    private static readonly MethodInfo MapMethod = typeof(ObjectMapper<TSource, TDestination>).GetMethod(nameof(Map));

    public virtual bool IsMatch(TypePair context) =>
        typeof(TSource).IsAssignableFrom(context.SourceType) && typeof(TDestination).IsAssignableFrom(context.DestinationType);

    public abstract TDestination Map(TSource source, TDestination destination, Type sourceType, Type destinationType, ResolutionContext context);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Expression.Call(Expression.Constant(this), MapMethod, sourceExpression.To(typeof(TSource)), destExpression.To(typeof(TDestination)),
            Expression.Constant(sourceExpression.Type), Expression.Constant(destExpression.Type), ExpressionTools.Context);
}

internal static class ObjectMapperExtensions
{
#if NETSTANDARD2_0
    // Interfaces cannot have default members here, so a mapper has the method without the interface
    // declaring it.
    internal static TypePair? AssociatedTypes(this IObjectMapper mapper, TypePair types) => mapper is IObjectMapperInfo info
        ? info.GetAssociatedTypes(types)
        : (TypePair?)mapper.GetType().GetMethod("GetAssociatedTypes", [typeof(TypePair)])?.Invoke(mapper, [types]);
#else
    internal static TypePair? AssociatedTypes(this IObjectMapper mapper, TypePair types) => mapper.GetAssociatedTypes(types);
#endif
}
