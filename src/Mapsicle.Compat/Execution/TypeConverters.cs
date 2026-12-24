using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>What ConvertUsing configured: the whole map, replaced.</summary>
public abstract class TypeConverter
{
    public abstract Expression GetExpression(IGlobalConfiguration configuration, ParameterExpression[] parameters);

    /// <summary>Makes a converter configured on open types fit one closed pair.</summary>
    public virtual void CloseGenerics(TypeMapConfiguration openMapConfig, TypePair closedTypes) { }

    /// <summary>The expression ProjectTo uses, or null when a query cannot use this converter.</summary>
    public virtual LambdaExpression ProjectToExpression => null;
}

/// <summary>Converts with a function.</summary>
public class LambdaTypeConverter(LambdaExpression lambda) : TypeConverter
{
    public LambdaExpression Lambda { get; } = lambda;
    public override Expression GetExpression(IGlobalConfiguration configuration, ParameterExpression[] parameters) => Lambda.InlineConverted(parameters);
}

/// <summary>Converts with an expression, which a query can use too.</summary>
public sealed class ExpressionTypeConverter(LambdaExpression lambda) : LambdaTypeConverter(lambda)
{
    public override LambdaExpression ProjectToExpression => Lambda;
}

/// <summary>Converts with an <see cref="ITypeConverter{TSource, TDestination}"/>.</summary>
public sealed class ClassTypeConverter(Type converterType, Type converterInterface) : TypeConverter
{
    public Type ConverterType { get; private set; } = converterType;
    public Type ConverterInterface { get; } = converterInterface;

    public override Expression GetExpression(IGlobalConfiguration configuration, ParameterExpression[] parameters) =>
        Call(ContextCalls.CreateInstance(ConverterType).To(ConverterInterface), ConverterInterface.GetMethod("Convert"), parameters);

    public override void CloseGenerics(TypeMapConfiguration openMapConfig, TypePair closedTypes)
    {
        Type[] arguments =
        [
            .. openMapConfig.SourceType.IsGenericTypeDefinition ? closedTypes.SourceType.GenericTypeArguments : [],
            .. openMapConfig.DestinationType.IsGenericTypeDefinition ? closedTypes.DestinationType.GenericTypeArguments : [],
        ];
        ConverterType = ConverterType.MakeGenericType([.. arguments.Take(ConverterType.GenericParametersCount())]);
    }
}
