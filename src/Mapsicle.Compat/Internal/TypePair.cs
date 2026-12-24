using System.Runtime.CompilerServices;

namespace AutoMapper.Internal;

/// <summary>A source type and the destination type it maps to.</summary>
[DebuggerDisplay("{SourceType.Name}, {DestinationType.Name}")]
public readonly record struct TypePair(Type SourceType, Type DestinationType)
{
    public bool IsConstructedGenericType => SourceType.IsConstructedGenericType || DestinationType.IsConstructedGenericType;
    public bool ContainsGenericParameters => SourceType.ContainsGenericParameters || DestinationType.ContainsGenericParameters;

    public bool Equals(TypePair other) => SourceType == other.SourceType && DestinationType == other.DestinationType;

    public override int GetHashCode() =>
        Compatibility.Combine(RuntimeHelpers.GetHashCode(SourceType), RuntimeHelpers.GetHashCode(DestinationType));

    public TypePair Reverse() => new(DestinationType, SourceType);

    /// <summary>
    /// Fills the open sides of this pair with the type arguments of a closed pair. A side with no
    /// arguments of its own borrows the other side's.
    /// </summary>
    public TypePair CloseGenericTypes(TypePair closedTypes)
    {
        var sourceArguments = closedTypes.SourceType.GenericTypeArguments;
        var destinationArguments = closedTypes.DestinationType.GenericTypeArguments;
        return new(
            Close(SourceType, sourceArguments.Length == 0 ? destinationArguments : sourceArguments),
            Close(DestinationType, destinationArguments.Length == 0 ? sourceArguments : destinationArguments));

        static Type Close(Type type, Type[] arguments) => type.IsGenericTypeDefinition ? type.MakeGenericType(arguments) : type;
    }

    public TypePair GetTypeDefinitionIfGeneric()
    {
        return new(Definition(SourceType), Definition(DestinationType));

        static Type Definition(Type type) => type.IsGenericType ? type.GetGenericTypeDefinition() : type;
    }

    internal bool IsCollection() => SourceType.IsCollection() && DestinationType.IsCollection();

    internal void CheckIsDerivedFrom(TypePair baseTypes)
    {
        SourceType.CheckIsDerivedFrom(baseTypes.SourceType);
        DestinationType.CheckIsDerivedFrom(baseTypes.DestinationType);
    }
}

/// <summary>
/// One request for a plan: the types the caller named, the types the objects turned out to have, and
/// the member being filled, which only labels an error.
/// </summary>
public readonly record struct MapRequest(TypePair RequestedTypes, TypePair RuntimeTypes, MemberMap MemberMap)
{
    public MapRequest(TypePair types) : this(types, types, null) { }

    public bool Equals(MapRequest other) => RequestedTypes.Equals(other.RequestedTypes) && RuntimeTypes.Equals(other.RuntimeTypes);

    public override int GetHashCode() => Compatibility.Combine(RequestedTypes.GetHashCode(), RuntimeTypes.GetHashCode());
}
