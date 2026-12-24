namespace AutoMapper;

/// <summary>A change applied to mapped values of one type.</summary>
public readonly record struct ValueTransformerConfiguration(Type ValueType, LambdaExpression TransformerExpression)
{
    public bool IsMatch(MemberMap memberMap) =>
        ValueType.IsAssignableFrom(memberMap.SourceType) && memberMap.DestinationType.IsAssignableFrom(ValueType);
}

public static class ValueTransformerConfigurationExtensions
{
    /// <summary>Changes every mapped value of type <typeparamref name="TValue"/>.</summary>
    public static void Add<TValue>(this List<ValueTransformerConfiguration> valueTransformers, Expression<Func<TValue, TValue>> transformer) =>
        valueTransformers.Add(new(typeof(TValue), transformer));
}
