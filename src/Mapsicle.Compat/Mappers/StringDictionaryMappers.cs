using static System.Linq.Expressions.Expression;

namespace AutoMapper.Internal.Mappers;

/// <summary>Fills an object from a dictionary whose keys are member names, or paths such as "Customer.Name".</summary>
public sealed class FromStringDictionaryMapper : IObjectMapper
{
    private static readonly MethodInfo MapMethod = ExpressionTools.Method(typeof(FromStringDictionaryMapper), nameof(Map));

    public bool IsMatch(TypePair context) => typeof(IDictionary<string, object>).IsAssignableFrom(context.SourceType);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Call(MapMethod, sourceExpression.To(typeof(IDictionary<string, object>)), destExpression.Boxed(), Constant(destExpression.Type), ExpressionTools.Context, Constant(profileMap));

    private static object Map(IDictionary<string, object> source, object destination, Type destinationType, ResolutionContext context, ProfileMap profileMap)
    {
        destination ??= ObjectFactory.CreateInstance(destinationType);
        var matched = 0;
        foreach (var member in profileMap.CreateTypeDetails(destinationType).WriteAccessors)
        {
            if (TryFind(source, member, destinationType, out var value))
            {
                member.SetMemberValue(destination, context.MapMember(member, value, destination));
                matched++;
            }
        }
        if (matched < source.Count)
        {
            foreach (var path in source.Keys.Where(key => key.Contains('.')).ToArray())
            {
                MapPath(source[path], ReflectionHelper.GetMemberPath(destinationType, path), destination, context);
            }
        }
        return destination;
    }

    private static bool TryFind(IDictionary<string, object> source, MemberInfo member, Type destinationType, out object value)
    {
        if (source.TryGetValue(member.Name, out value))
        {
            return true;
        }
        var matches = source.Where(entry => entry.Key.Trim() == member.Name).Take(2).ToArray();
        if (matches.Length > 1)
        {
            throw new AutoMapperMappingException($"Multiple matching keys were found in the source dictionary for destination member {member}.", null,
                new TypePair(typeof(IDictionary<string, object>), destinationType));
        }
        value = matches.Length == 1 ? matches[0].Value : null;
        return matches.Length == 1;
    }

    private static void MapPath(object value, MemberInfo[] path, object destination, ResolutionContext context)
    {
        for (var index = 0; index < path.Length - 1; index++)
        {
            var member = path[index];
            var child = member.GetMemberValue(destination);
            if (child == null)
            {
                if (!member.CanBeSet())
                {
                    return;
                }
                child = ObjectFactory.CreateInstance(member.GetMemberType());
                member.SetMemberValue(destination, child);
            }
            destination = child;
        }
        var last = path[path.Length - 1];
        last.SetMemberValue(destination, context.MapMember(last, value, destination));
    }
}

/// <summary>Turns an object into a dictionary of its members. The values are the same objects, not mapped.</summary>
public sealed class ToStringDictionaryMapper : IObjectMapper
{
    private static readonly MethodInfo MapMethod = ExpressionTools.Method(typeof(ToStringDictionaryMapper), nameof(Map));

    public bool IsMatch(TypePair context) => typeof(IDictionary<string, object>).IsAssignableFrom(context.DestinationType);

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Call(MapMethod, sourceExpression.Boxed(), Constant(profileMap));

    private static Dictionary<string, object> Map(object source, ProfileMap profileMap) =>
        profileMap.CreateTypeDetails(source.GetType()).ReadAccessors.ToDictionary(member => member.Name, member => member.GetMemberValue(source));
}
