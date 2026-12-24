using System.Collections;
using System.Dynamic;

namespace AutoMapper.Internal;

/// <summary>Questions asked of a type while a plan is being built. None of this runs per call.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TypeExtensions
{
    public const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    public const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static bool IsNullableType(this Type type) => type.IsGenericType(typeof(Nullable<>));
    public static bool IsCollection(this Type type) => type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);
    public static bool IsListType(this Type type) => typeof(IList).IsAssignableFrom(type);
    public static bool IsDynamic(this Type type) => typeof(IDynamicMetaObjectProvider).IsAssignableFrom(type);
    public static bool IsGenericType(this Type type, Type genericType) => type.IsGenericType && type.GetGenericTypeDefinition() == genericType;
    public static Type GetICollectionType(this Type type) => type.GetGenericInterface(typeof(ICollection<>));
    public static Type GetIEnumerableType(this Type type) => type.GetGenericInterface(typeof(IEnumerable<>));

    /// <summary>
    /// The closed form of <paramref name="genericInterface"/> the type is or implements. When it
    /// implements several, the last one reflection lists.
    /// </summary>
    public static Type GetGenericInterface(this Type type, Type genericInterface) =>
        type.IsGenericType(genericInterface) ? type : Array.FindLast(type.GetInterfaces(), candidate => candidate.IsGenericType(genericInterface));

    /// <summary>
    /// Matched by name because the interface is missing from netstandard2.0, while a caller on a
    /// newer runtime can still hand one to this build.
    /// </summary>
    internal static bool IsReadOnlySet(this Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition().FullName == "System.Collections.Generic.IReadOnlySet`1";

    public static IEnumerable<Type> GetTypeInheritance(this Type type)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            yield return current;
        }
    }

    public static ConstructorInfo[] GetDeclaredConstructors(this Type type) => type.GetConstructors(InstanceFlags);
    public static int GenericParametersCount(this Type type) => type.GetTypeInfo().GenericTypeParameters.Length;

    public static void CheckIsDerivedFrom(this Type derivedType, Type baseType)
    {
        if (!baseType.IsAssignableFrom(derivedType) && !derivedType.IsGenericTypeDefinition && !baseType.IsGenericTypeDefinition)
        {
            throw new ArgumentOutOfRangeException(nameof(derivedType), $"{derivedType} is not derived from {baseType}.");
        }
    }

    public static PropertyInfo GetInheritedProperty(this Type type, string name) =>
        type.FromHierarchy(level => level.GetProperty(name, InstanceFlags));

    public static FieldInfo GetInheritedField(this Type type, string name) =>
        type.FromHierarchy(level => level.GetField(name, InstanceFlags));

    public static MethodInfo GetInheritedMethod(this Type type, string name) =>
        type.FromHierarchy(level => level.GetInstanceMethod(name)) ?? throw MissingMember(type, name);

    public static MemberInfo GetFieldOrProperty(this Type type, string name) =>
        type.GetInheritedProperty(name) ?? (MemberInfo)type.GetInheritedField(name) ?? throw MissingMember(type, name);

    public static MethodInfo GetStaticMethod(this Type type, string name) => type.GetMethod(name, StaticFlags);

    public static MethodInfo GetInstanceMethod(this Type type, string name) =>
        (MethodInfo)type.GetMember(name, MemberTypes.Method, InstanceFlags).FirstOrDefault();

    /// <summary>The generic definition with that many parameters, for picking one LINQ overload.</summary>
    public static MethodInfo StaticGenericMethod(this Type type, string methodName, int parametersCount) =>
        type.GetMember(methodName, MemberTypes.Method, BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .Cast<MethodInfo>()
            .FirstOrDefault(method => method.IsGenericMethodDefinition && method.GetParameters().Length == parametersCount)
        ?? throw new ArgumentOutOfRangeException(nameof(methodName), $"Cannot find suitable method {type}.{methodName}({parametersCount} parameters).");

    // The type itself, then its base classes from the nearest up, then its interfaces, so the
    // most derived declaration of a hidden member wins.
    private static TMember FromHierarchy<TMember>(this Type type, Func<Type, TMember> find) where TMember : MemberInfo
    {
        foreach (var level in type.GetTypeInheritance().Concat(type.GetInterfaces()))
        {
            if (find(level) is { } member)
            {
                return member;
            }
        }
        return null;
    }

    private static ArgumentOutOfRangeException MissingMember(Type type, string name) =>
        new(nameof(name), $"Cannot find member {name} of type {type}.");
}
