using static System.Linq.Expressions.Expression;

namespace AutoMapper.QueryableExtensions.Impl;

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class AssignableProjectionMapper : IProjectionMapper
{
    public bool IsMatch(TypePair context) => context.DestinationType.IsAssignableFrom(context.SourceType);
    public Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps) =>
        resolvedSource.To(request.DestinationType);
}

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EnumProjectionMapper : IProjectionMapper
{
    public bool IsMatch(TypePair context) => context.IsEnumToEnum() || context.IsUnderlyingTypeToEnum() || context.IsEnumToUnderlyingType();
    public Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps) =>
        Convert(resolvedSource, request.DestinationType);
}

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class NullableSourceProjectionMapper : IProjectionMapper
{
    public bool IsMatch(TypePair context) =>
        context.DestinationType.IsValueType && !context.DestinationType.IsNullableType() && context.SourceType.IsNullableType();
    public Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps) =>
        Coalesce(resolvedSource, New(request.DestinationType));
}

[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class StringProjectionMapper : IProjectionMapper
{
    public bool IsMatch(TypePair context) => context.DestinationType == typeof(string);
    public Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps) =>
        Call(resolvedSource, ExpressionTools.ObjectToString);
}

/// <summary>Selects each item, then turns the result into the destination collection.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EnumerableProjectionMapper : IProjectionMapper
{
    private static readonly MethodInfo SelectMethod = typeof(Enumerable).StaticGenericMethod(nameof(Enumerable.Select), parametersCount: 2);
    private static readonly MethodInfo ToArrayMethod = typeof(Enumerable).StaticGenericMethod(nameof(Enumerable.ToArray), parametersCount: 1);
    private static readonly MethodInfo ToListMethod = typeof(Enumerable).StaticGenericMethod(nameof(Enumerable.ToList), parametersCount: 1);

    public bool IsMatch(TypePair context) => context.IsCollection();

    public Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps)
    {
        var destinationType = request.DestinationType;
        var destinationItemType = ReflectionHelper.GetElementType(destinationType);
        var sourceItemType = ReflectionHelper.GetElementType(request.SourceType);
        var items = resolvedSource;
        if (sourceItemType != destinationItemType)
        {
            var itemProjection = configuration.ProjectionBuilder.CreateProjection(request.InnerRequest(sourceItemType, destinationItemType), letPropertyMaps.New());
            if (itemProjection.Empty)
            {
                return null;
            }
            items = itemProjection.Chain(items, Select);
        }
        if (destinationType.IsAssignableFrom(items.Type))
        {
            return items;
        }
        var convert = (destinationType.IsArray ? ToArrayMethod : ToListMethod).MakeGenericMethod(destinationItemType);
        if (destinationType.IsAssignableFrom(convert.ReturnType))
        {
            return Call(convert, items);
        }
        return destinationType.GetConstructor([items.Type]) is { } constructor ? New(constructor, items) : items;
    }

    private static Expression Select(Expression source, LambdaExpression lambda) =>
        Call(SelectMethod.MakeGenericMethod(lambda.Parameters[0].Type, lambda.ReturnType), source, lambda);
}
