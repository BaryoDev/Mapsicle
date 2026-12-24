namespace AutoMapper.Internal;

/// <summary>Questions asked of a member while a plan is being built.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ReflectionHelper
{
    public static Type FirstParameterType(this MethodBase method) => method.GetParameters()[0].ParameterType;
    public static Type GetElementType(Type type) => type.IsArray ? type.GetElementType() : GetEnumerableElementType(type);
    public static Type GetEnumerableElementType(Type type) => type.GetIEnumerableType()?.GenericTypeArguments[0] ?? typeof(object);
    public static bool IsPublic(this PropertyInfo property) => (property.GetGetMethod() ?? property.GetSetMethod()) != null;
    public static bool Has<TAttribute>(this MemberInfo member) where TAttribute : Attribute => member.IsDefined(typeof(TAttribute));

    public static bool CanBeSet(this MemberInfo member) => member switch
    {
        PropertyInfo property => property.CanWrite,
        FieldInfo field => !field.IsInitOnly,
        _ => throw NotAValueMember(member),
    };

    public static Type GetMemberType(this MemberInfo member) => member switch
    {
        PropertyInfo property => property.PropertyType,
        FieldInfo field => field.FieldType,
        MethodInfo method => method.ReturnType,
        null => throw new ArgumentNullException(nameof(member)),
        _ => throw NotAValueMember(member),
    };

    public static object GetMemberValue(this MemberInfo member, object target) => member switch
    {
        PropertyInfo property => property.GetValue(target, null),
        FieldInfo field => field.GetValue(target),
        _ => throw NotAValueMember(member),
    };

    /// <summary>Writes the member, or does nothing when it is read only.</summary>
    public static void SetMemberValue(this MemberInfo member, object target, object value)
    {
        if (!member.CanBeSet())
        {
            return;
        }
        if (member is PropertyInfo property)
        {
            property.SetValue(target, value, null);
        }
        else
        {
            ((FieldInfo)member).SetValue(target, value);
        }
    }

    /// <summary>Maps a value into the declared type of a member, on top of what the member holds now.</summary>
    internal static object MapMember(this ResolutionContext context, MemberInfo member, object value, object owner = null) =>
        context.MapUntyped(value, owner == null ? null : member.GetMemberValue(owner), null, member.GetMemberType(), MemberMap.Detached);

    public static MemberInfo[] GetMemberPath(Type type, string fullMemberName, TypeMap typeMap = null) =>
        GetMemberPath(type, fullMemberName.Split('.'), typeMap);

    /// <summary>
    /// Finds each name in turn, reading through the element type of a generic collection. A single
    /// name goes through the map's own naming rules while they are still loaded.
    /// </summary>
    public static MemberInfo[] GetMemberPath(Type type, string[] memberNames, TypeMap typeMap = null)
    {
        if (memberNames.Length == 1 && typeMap?.SourceTypeDetails is { } sourceDetails)
        {
            return [sourceDetails.GetMember(memberNames[0])];
        }
        var path = new MemberInfo[memberNames.Length];
        var current = type;
        for (var index = 0; index < memberNames.Length; index++)
        {
            var owner = current.IsGenericType && current.IsCollection() ? current.GenericTypeArguments[0] : current;
            var name = memberNames[index];
            path[index] = owner.GetInheritedProperty(name) ?? (MemberInfo)owner.GetInheritedField(name) ?? owner.GetInheritedMethod(name);
            current = path[index].GetMemberType();
        }
        return path;
    }

    /// <summary>The single member a selector names, seen through conversions.</summary>
    public static MemberInfo FindProperty(LambdaExpression lambdaExpression)
    {
        var body = lambdaExpression.Body;
        while (body is UnaryExpression unary)
        {
            body = unary.Operand;
        }
        if (body is MemberExpression { Expression.NodeType: ExpressionType.Parameter or ExpressionType.Convert } access)
        {
            return access.Member;
        }
        throw new ArgumentException(
            $"Expression '{lambdaExpression}' must resolve to top-level member and not any child object's properties. You can use ForPath, a custom resolver on the child type or the AfterMap option instead.",
            nameof(lambdaExpression));
    }

    private static ArgumentOutOfRangeException NotAValueMember(MemberInfo member) =>
        new(nameof(member), "Expected a property or field, not " + member);
}
