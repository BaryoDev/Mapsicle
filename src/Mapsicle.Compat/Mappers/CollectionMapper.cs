using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Internal.Mappers;

/// <summary>Maps each item of a collection, into the collection already there when there is one.</summary>
public sealed class CollectionMapper : IObjectMapper
{
    public TypePair? GetAssociatedTypes(TypePair context) => new(ReflectionHelper.GetElementType(context.SourceType), ReflectionHelper.GetElementType(context.DestinationType));

    public bool IsMatch(TypePair context) => context.IsCollection();

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var destinationType = destExpression.Type;
        if (destinationType.IsArray)
        {
            return ArrayPlans.Build(configuration, profileMap, sourceExpression, destinationType);
        }
        if (destinationType.IsGenericType(typeof(ReadOnlyCollection<>)))
        {
            return Wrapped(typeof(List<>), destinationType);
        }
        if (destinationType.IsGenericType(typeof(ReadOnlyDictionary<,>)))
        {
            return Wrapped(typeof(Dictionary<,>), destinationType);
        }
        if (destinationType.IsGenericType(typeof(IReadOnlyDictionary<,>)))
        {
            return Wrapped(typeof(Dictionary<,>), typeof(ReadOnlyDictionary<,>).MakeGenericType(destinationType.GenericTypeArguments));
        }
        if (destinationType == typeof(NameValueCollection) && sourceExpression.Type == typeof(NameValueCollection))
        {
            return New(typeof(NameValueCollection).GetConstructor([typeof(NameValueCollection)]), sourceExpression);
        }
        return MapInto(configuration, profileMap, memberMap, sourceExpression, destExpression);

        // A read only wrapper cannot be added to, so what it wraps is mapped first.
        Expression Wrapped(Type inner, Type wrapper) => New(wrapper.GetConstructors()[0],
            MapInto(configuration, profileMap, memberMap, sourceExpression, Default(inner.MakeGenericType(destinationType.GenericTypeArguments))));
    }

    private static Expression MapInto(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression source, Expression destination)
    {
        var mustUseDestination = memberMap is { MustUseDestination: true };
        var target = CollectionTarget.Find(destination, mustUseDestination);
        var sourceItemType = ReflectionHelper.GetEnumerableElementType(source.Type);
        if (target == null || (source.Type == sourceItemType && destination.Type == target.ItemType))
        {
            return destination.Type.IsAssignableFrom(source.Type) ? source : Throw(New(typeof(NotSupportedException).GetConstructor([typeof(string)]),
                Constant($"Unknown collection. Consider a custom type converter from {source.Type} to {destination.Type}.")), destination.Type);
        }

        var item = Parameter(sourceItemType, "item");
        var mappedItem = configuration.MapExpression(profileMap, new(sourceItemType, target.ItemType), item);
        var passed = Variable(target.Existing.Type, "passedDestination");
        var body = new List<Expression>();
        var variables = new List<ParameterExpression> { passed };
        // One context for all the items, so a reference shared between two of them stays shared.
        if (ContextCalls.EnsureOwnContext(configuration.ResolveTypeMap(sourceItemType, target.ItemType)) is { } ensureOwnContext)
        {
            body.Add(ensureOwnContext);
        }
        body.Add(Assign(passed, target.Existing));
        var result = passed;
        if (!mustUseDestination)
        {
            result = Variable(passed.Type, "collectionDestination");
            variables.Add(result);
            body.Add(Assign(result, Coalesce(passed, ObjectFactory.GenerateConstructorExpression(passed.Type))));
        }
        var addItems = Loops.ForEach(item, source, Call(result, target.Add, mappedItem));
        body.Add(Call(result, target.Clear));
        body.Add(ContextCalls.IsOverMaxDepth(memberMap?.TypeMap) is { } isOver ? IfThen(Not(isOver), addItems) : addItems);
        body.Add(result);
        return Block(variables, body);
    }

    /// <summary>How items are added to a destination collection.</summary>
    private sealed record CollectionTarget(Expression Existing, Type ItemType, MethodInfo Add, MethodInfo Clear)
    {
        internal static CollectionTarget Find(Expression destination, bool mustUseDestination)
        {
            var type = destination.Type;
            if (type.IsValueType && !mustUseDestination)
            {
                // An immutable collection such as ImmutableArray, whose Add returns another one.
                return null;
            }
            if (type.GetICollectionType() is { } collectionType)
            {
                return For(destination, collectionType);
            }
            var itemType = ReflectionHelper.GetEnumerableElementType(type);
            if (type.IsListType())
            {
                return new(destination, itemType, typeof(IList).GetMethod(nameof(IList.Add)), typeof(IList).GetMethod(nameof(IList.Clear)));
            }
            if (!type.IsInterface)
            {
                return null;
            }
            // An interface with no Add, such as IEnumerable or IReadOnlyList.
            collectionType = (type.IsReadOnlySet() ? typeof(HashSet<>) : typeof(ICollection<>)).MakeGenericType(itemType);
            return For(Convert(mustUseDestination ? destination : ExpressionTools.Null, collectionType), collectionType);
        }

        private static CollectionTarget For(Expression existing, Type collectionType) => new(existing, collectionType.GenericTypeArguments[0],
            collectionType.GetMethod("Add"),
            existing.Type.IsListType() ? typeof(IList).GetMethod(nameof(IList.Clear)) : collectionType.GetMethod("Clear"));
    }
}

/// <summary>Maps to an array, which has to be created at its final size.</summary>
internal static class ArrayPlans
{
    private static readonly MethodInfo CountMethod = typeof(Enumerable).StaticGenericMethod(nameof(Enumerable.Count), parametersCount: 1);
    private static readonly MethodInfo ToArrayMethod = typeof(Enumerable).StaticGenericMethod(nameof(Enumerable.ToArray), parametersCount: 1);
    private static readonly MethodInfo CopyToMethod = typeof(Array).GetMethod(nameof(Array.CopyTo), [typeof(Array), typeof(int)]);
    private static readonly MethodInfo MapMultidimensionalMethod = ExpressionTools.Method(typeof(ArrayPlans), nameof(MapMultidimensional));

    internal static Expression Build(IGlobalConfiguration configuration, ProfileMap profileMap, Expression source, Type destinationType)
    {
        var itemType = destinationType.GetElementType();
        if (destinationType.GetArrayRank() > 1)
        {
            return Call(MapMultidimensionalMethod, source, Constant(itemType), ExpressionTools.Context).To(destinationType);
        }
        var destination = Variable(destinationType, "destinationArray");
        var sourceItemType = source.Type.IsArray ? source.Type.GetElementType() : source.Type.GetIEnumerableType()?.GenericTypeArguments[0];
        var copies = sourceItemType != null && itemType.IsAssignableFrom(sourceItemType) && configuration.FindTypeMapFor(sourceItemType, itemType) == null;
        if (copies && !source.Type.IsArray)
        {
            return Call(ToArrayMethod.MakeGenericMethod(sourceItemType), source);
        }
        sourceItemType ??= typeof(object);
        var create = Assign(destination, NewArrayBounds(itemType, source.Type.IsArray ? ArrayLength(source) : Call(CountMethod.MakeGenericMethod(sourceItemType), source)));
        if (copies)
        {
            return Block([destination], create, Call(source, CopyToMethod, destination, Constant(0)), destination);
        }
        var index = Variable(typeof(int), "destinationArrayIndex");
        var item = Parameter(sourceItemType, "sourceItem");
        var mappedItem = configuration.MapExpression(profileMap, new(sourceItemType, itemType), item);
        return Block([destination, index],
            create,
            Assign(index, Constant(0)),
            Loops.ForEach(item, source, Assign(ArrayAccess(destination, PostIncrementAssign(index)), mappedItem)),
            destination);
    }

    private static Array MapMultidimensional(Array source, Type destinationItemType, ResolutionContext context)
    {
        var sourceItemType = source.GetType().GetElementType();
        var destination = Array.CreateInstance(destinationItemType, [.. Enumerable.Range(0, source.Rank).Select(source.GetLength)]);
        var filler = new MultidimensionalArrayFiller(destination);
        foreach (var item in source)
        {
            filler.NewValue(context.MapUntyped(item, null, sourceItemType, destinationItemType));
        }
        return destination;
    }
}

/// <summary>Fills an array of any rank from a flat sequence, the last dimension moving fastest.</summary>
public readonly struct MultidimensionalArrayFiller(Array destination)
{
    private readonly int[] _indices = new int[destination.Rank];

    public void NewValue(object value)
    {
        for (var dimension = _indices.Length - 1; _indices[dimension] == destination.GetLength(dimension); dimension--)
        {
            if (dimension == 0)
            {
                throw new InvalidOperationException("Not enough room in destination array " + destination);
            }
            _indices[dimension] = 0;
            _indices[dimension - 1]++;
        }
        destination.SetValue(value, _indices);
        _indices[_indices.Length - 1]++;
    }
}
