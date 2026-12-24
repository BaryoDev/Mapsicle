namespace AutoMapper;

/// <summary>A finished configuration. Create one per application and share it.</summary>
public interface IConfigurationProvider
{
    /// <summary>Checks that every member of every map has a source, and throws <see cref="AutoMapperConfigurationException"/> when one does not.</summary>
    void AssertConfigurationIsValid();

    /// <summary>Creates a mapper that makes resolvers and converters with the configured service constructor.</summary>
    IMapper CreateMapper();

    /// <summary>Creates a mapper that makes resolvers and converters with the given function.</summary>
    IMapper CreateMapper(Func<Type, object> serviceCtor);

    /// <summary>The expression that maps the pair, to see what a mapping does.</summary>
    LambdaExpression BuildExecutionPlan(Type sourceType, Type destinationType);

    /// <summary>Compiles every map now instead of on first use.</summary>
    void CompileMappings();
}
