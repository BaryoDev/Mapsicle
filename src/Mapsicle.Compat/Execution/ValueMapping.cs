using System.Collections;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Maps one value inside a plan, and decides what a null source gives.</summary>
internal static class ValueMapping
{
    // The pairs whose built in mapper is being asked for an expression. Seeing one again means the
    // type contains itself, as in class Tree : List<Tree>, and asking again would never end.
    [ThreadStatic]
    private static HashSet<TypePair> s_building;

    internal static Expression Build(MapperConfiguration configuration, ProfileMap profileMap, TypePair types, Expression source, MemberMap memberMap = null, Expression destination = null)
    {
        destination ??= Default(types.DestinationType);
        Expression mapped = null;
        bool checkNull;
        if (configuration.ResolveTypeMap(types) is { } typeMap)
        {
            typeMap.CheckProjection();
            // The map tests its own source for null, but it does not know about the member.
            var overridesNull = memberMap?.AllowNull is { } allowNull && allowNull != profileMap.AllowNullDestinationValues;
            checkNull = !typeMap.HasTypeConverter && (!destination.IsDefault() || overridesNull);
            if (!typeMap.HasDerivedTypesToInclude)
            {
                typeMap.Seal(configuration);
                // Null while the map itself is being built, which is how a type that contains
                // itself ends up mapped through the context.
                if (typeMap.MapExpression != null)
                {
                    mapped = typeMap.Invoke(source, destination);
                }
            }
        }
        else
        {
            mapped = UseMapper(configuration, profileMap, types, source, memberMap, destination);
            checkNull = !IsSourceItself(mapped, source);
        }
        mapped = mapped == null ? ContextCalls.Map(types, source, destination, memberMap) : mapped.To(types.DestinationType);
        return checkNull ? GuardNullSource(profileMap, source, destination, mapped, memberMap) : mapped;
    }

    /// <summary>Whether the value is handed over as it is, at most seen as another type, so null stays null.</summary>
    private static bool IsSourceItself(Expression mapped, Expression source) =>
        mapped == source || (mapped is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } convert && convert.Operand == source);

    private static Expression UseMapper(MapperConfiguration configuration, ProfileMap profileMap, TypePair types, Expression source, MemberMap memberMap, Expression destination)
    {
        if (configuration.FindMapper(types) is not { } mapper)
        {
            return null;
        }
        s_building ??= [];
        if (!s_building.Add(types))
        {
            return null;
        }
        try
        {
            return mapper.MapExpression(configuration, profileMap, memberMap, source, destination);
        }
        finally
        {
            s_building.Remove(types);
        }
    }

    /// <summary>
    /// <paramref name="mapped"/>, unless the source is null. Then a destination already there is
    /// kept, with a collection emptied, and otherwise the result is null or an empty value as the
    /// profile and the member allow.
    /// </summary>
    internal static Expression GuardNullSource(ProfileMap profileMap, Expression source, Expression destination, Expression mapped, MemberMap memberMap)
    {
        if (source.Type.IsValueType && !source.Type.IsNullableType())
        {
            return mapped;
        }
        var isCollection = destination.Type.IsCollection();
        var mustUseDestination = memberMap is { MustUseDestination: true };
        var whenNull = memberMap == null ? destination.IfNull(Empty(), Cleared()) : mustUseDestination ? Cleared() : Empty();
        return source.IfNull(whenNull, mapped);

        Expression Empty()
        {
            var allowsNull = isCollection ? profileMap.AllowsNullCollectionsFor(memberMap) : profileMap.AllowsNullDestinationValuesFor(memberMap);
            if (allowsNull)
            {
                return Default(destination.Type);
            }
            if (!destination.Type.IsArray)
            {
                return ObjectFactory.GenerateConstructorExpression(destination.Type);
            }
            var elementType = destination.Type.GetElementType();
            return destination.Type.GetArrayRank() is var rank and > 1
                ? NewArrayBounds(elementType, Enumerable.Repeat(Constant(0), rank))
                : Call(typeof(Array), nameof(Array.Empty), [elementType]);
        }

        Expression Cleared()
        {
            if (!isCollection)
            {
                return destination;
            }
            var existing = Variable(destination.Type, "collectionDestination");
            Expression collection = existing;
            MethodInfo clear;
            if (destination.Type.IsListType())
            {
                clear = typeof(IList).GetMethod(nameof(IList.Clear));
            }
            else
            {
                var collectionType = destination.Type.GetICollectionType();
                if (collectionType == null)
                {
                    if (!mustUseDestination)
                    {
                        return destination;
                    }
                    collectionType = typeof(ICollection<>).MakeGenericType(ReflectionHelper.GetEnumerableElementType(destination.Type));
                    collection = TypeAs(collection, collectionType);
                }
                clear = collectionType.GetMethod("Clear");
            }
            return Block([existing],
                Assign(existing, destination),
                IfThen(ReferenceNotEqual(collection, ExpressionTools.Null), Call(collection, clear)),
                existing);
        }
    }
}
