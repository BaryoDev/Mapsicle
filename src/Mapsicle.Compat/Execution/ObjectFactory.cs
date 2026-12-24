using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Creates destinations nothing was configured to construct.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ObjectFactory
{
    private static readonly ConcurrentDictionary<Type, Func<object>> Constructors = new();
    private static readonly ConstructorInfo InvalidTypeError = typeof(ArgumentException).GetConstructor([typeof(string), typeof(string)]);

    public static object CreateInstance(Type type) => Constructors.GetOrAdd(type, Compile)();

    public static object CreateInterfaceProxy(Type interfaceType) => CreateInstance(ProxyGenerator.GetProxyType(interfaceType));

    /// <summary>
    /// The parameterless constructor whatever its visibility, or one with only optional parameters.
    /// Common collection interfaces get the usual class. Anything else gives an expression that throws.
    /// </summary>
    public static Expression GenerateConstructorExpression(Type type)
    {
        if (type.IsValueType)
        {
            return Default(type);
        }
        if (type == typeof(string))
        {
            return Constant(string.Empty);
        }
        if (type.IsInterface)
        {
            return CreateForInterface(type);
        }
        return type.IsAbstract ? Invalid(type, $"Cannot create an instance of abstract type {type}.") : CallConstructor(type);
    }

    /// <summary>The value a caller leaving out an optional argument would pass.</summary>
    internal static Expression DefaultOf(ParameterInfo parameter) => Mapsicle.MemberResolution.DeclaredDefault(parameter) is { } value
        ? Constant(value).To(parameter.ParameterType)
        : Default(parameter.ParameterType);

    private static Func<object> Compile(Type type) => Lambda<Func<object>>(GenerateConstructorExpression(type).To(typeof(object))).Compile();

    private static Expression CallConstructor(Type type)
    {
        var constructors = type.GetDeclaredConstructors();
        var constructor = Array.Find(constructors, candidate => candidate.GetParameters().Length == 0)
            ?? Array.Find(constructors, candidate => Array.TrueForAll(candidate.GetParameters(), parameter => parameter.IsOptional));
        return constructor == null
            ? Invalid(type, $"{type} needs to have a constructor with 0 args or only optional args. Validate your configuration for details.")
            : New(constructor, constructor.GetParameters().Select(DefaultOf));
    }

    private static Expression CreateForInterface(Type type)
    {
        var arguments = type.GenericTypeArguments;
        if (type.IsGenericType(typeof(IDictionary<,>)))
        {
            return New(typeof(Dictionary<,>).MakeGenericType(arguments)).To(type);
        }
        if (type.IsGenericType(typeof(IReadOnlyDictionary<,>)))
        {
            return New(typeof(ReadOnlyDictionary<,>).MakeGenericType(arguments).GetConstructors()[0], New(typeof(Dictionary<,>).MakeGenericType(arguments)));
        }
        if (type.IsGenericType(typeof(ISet<>)) || type.IsReadOnlySet())
        {
            return New(typeof(HashSet<>).MakeGenericType(arguments)).To(type);
        }
        return type.IsCollection()
            ? New(typeof(List<>).MakeGenericType(ReflectionHelper.GetEnumerableElementType(type))).To(type)
            : Invalid(type, $"Cannot create an instance of interface type {type}.");
    }

    private static Expression Invalid(Type type, string message) => Throw(New(InvalidTypeError, Constant(message), Constant("type")), type);
}
