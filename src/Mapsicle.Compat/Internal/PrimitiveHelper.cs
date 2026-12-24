namespace AutoMapper.Internal;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class PrimitiveHelper
{
    /// <summary>Appends the value unless the list already holds it.</summary>
    public static bool TryAdd<T>(this List<T> list, T value)
    {
        if (list.Contains(value))
        {
            return false;
        }
        list.Add(value);
        return true;
    }

    internal static void AddMissing<T>(this List<T> list, IEnumerable<T> values)
    {
        foreach (var value in values)
        {
            list.TryAdd(value);
        }
    }

    public static bool IsEnumToEnum(this TypePair types) => types.SourceType.IsEnum && types.DestinationType.IsEnum;

    public static bool IsUnderlyingTypeToEnum(this TypePair types) =>
        types.DestinationType.IsEnum && types.SourceType.IsAssignableFrom(Enum.GetUnderlyingType(types.DestinationType));

    public static bool IsEnumToUnderlyingType(this TypePair types) =>
        types.SourceType.IsEnum && types.DestinationType.IsAssignableFrom(Enum.GetUnderlyingType(types.SourceType));
}
