using static System.Linq.Expressions.Expression;

namespace AutoMapper.Internal.Mappers;

/// <summary>
/// Maps the value inside a nullable source, whatever its type maps to. The core does so only for pairs
/// that need no conversion, and takes the default for a null where the profile decides here.
/// </summary>
public sealed class NullableSourceMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.SourceType.IsNullableType();
    public TypePair? GetAssociatedTypes(TypePair initialTypes) => Inner(initialTypes);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        configuration.MapExpression(profileMap, Inner(new(sourceExpression.Type, destExpression.Type)), Property(sourceExpression, "Value"), memberMap, destExpression);

    private static TypePair Inner(TypePair types) => new(Nullable.GetUnderlyingType(types.SourceType), types.DestinationType);
}

/// <summary>Maps to the type inside a nullable destination. The core has this in each of its rules.</summary>
public sealed class NullableDestinationMapper : IObjectMapper
{
    public bool IsMatch(TypePair context) => context.DestinationType.IsNullableType();
    public TypePair? GetAssociatedTypes(TypePair initialTypes) => Inner(initialTypes);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        configuration.MapExpression(profileMap, Inner(new(sourceExpression.Type, destExpression.Type)), sourceExpression, memberMap);

    private static TypePair Inner(TypePair types) => new(types.SourceType, Nullable.GetUnderlyingType(types.DestinationType));
}

/// <summary>Maps the key and the value of a dictionary entry.</summary>
public sealed class KeyValueMapper : IObjectMapper
{
    public static bool IsKeyValue(Type type) => type.IsGenericType(typeof(KeyValuePair<,>));
    public bool IsMatch(TypePair context) => IsKeyValue(context.SourceType) && IsKeyValue(context.DestinationType);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression)
    {
        var from = sourceExpression.Type.GenericTypeArguments;
        var to = destExpression.Type.GenericTypeArguments;
        return New(destExpression.Type.GetConstructor(to), Map("Key", 0), Map("Value", 1));

        Expression Map(string name, int argument) => configuration.MapExpression(profileMap, new(from[argument], to[argument]), Property(sourceExpression, name));
    }
}
