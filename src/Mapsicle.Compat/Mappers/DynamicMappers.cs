using System.Dynamic;
using System.Runtime.CompilerServices;
using Microsoft.CSharp.RuntimeBinder;
using static System.Linq.Expressions.Expression;
using Binder = Microsoft.CSharp.RuntimeBinder.Binder;

namespace AutoMapper.Internal.Mappers;

/// <summary>Reads each destination member by name from a dynamic object, leaving out those it does not have.</summary>
public sealed class FromDynamicMapper : IObjectMapper
{
    private static readonly MethodInfo MapMethod = ExpressionTools.Method(typeof(FromDynamicMapper), nameof(Map));

    public bool IsMatch(TypePair context) => context.SourceType.IsDynamic() && !context.DestinationType.IsDynamic();

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Call(MapMethod, sourceExpression.Boxed(), destExpression.Boxed(), Constant(destExpression.Type), ExpressionTools.Context, Constant(profileMap));

    private static object Map(object source, object destination, Type destinationType, ResolutionContext context, ProfileMap profileMap)
    {
        destination ??= ObjectFactory.CreateInstance(destinationType);
        foreach (var member in profileMap.CreateTypeDetails(destinationType).WriteAccessors)
        {
            if (DynamicMembers.TryGet(source, member.Name, out var value))
            {
                member.SetMemberValue(destination, context.MapMember(member, value, destination));
            }
        }
        return destination;
    }
}

/// <summary>Sets every source member on a dynamic object.</summary>
public sealed class ToDynamicMapper : IObjectMapper
{
    private static readonly MethodInfo MapMethod = ExpressionTools.Method(typeof(ToDynamicMapper), nameof(Map));

    public bool IsMatch(TypePair context) => context.DestinationType.IsDynamic() && !context.SourceType.IsDynamic();

    public Expression MapExpression(IGlobalConfiguration configuration, ProfileMap profileMap, MemberMap memberMap, Expression sourceExpression, Expression destExpression) =>
        Call(MapMethod, sourceExpression.Boxed(), destExpression.Boxed(), Constant(destExpression.Type), ExpressionTools.Context, Constant(profileMap));

    private static object Map(object source, object destination, Type destinationType, ResolutionContext context, ProfileMap profileMap)
    {
        destination ??= ObjectFactory.CreateInstance(destinationType);
        foreach (var member in profileMap.CreateTypeDetails(source.GetType()).ReadAccessors)
        {
            DynamicMembers.Set(destination, member.Name, context.MapMember(member, member.GetMemberValue(source)));
        }
        return destination;
    }
}

/// <summary>Reads and writes members of a dynamic object the way C# would.</summary>
internal static class DynamicMembers
{
    private static readonly CSharpArgumentInfo Argument = CSharpArgumentInfo.Create(CSharpArgumentInfoFlags.None, null);

    internal static bool TryGet(object target, string name, out object value)
    {
        // The usual case, without an exception for each member that is missing.
        if (target is ExpandoObject)
        {
            return ((IDictionary<string, object>)target).TryGetValue(name, out value);
        }
        try
        {
            var site = CallSite<Func<CallSite, object, object>>.Create(Binder.GetMember(CSharpBinderFlags.None, name, null, [Argument]));
            value = site.Target(site, target);
            return true;
        }
        catch (RuntimeBinderException)
        {
            value = null;
            return false;
        }
    }

    internal static void Set(object target, string name, object value)
    {
        if (target is ExpandoObject)
        {
            ((IDictionary<string, object>)target)[name] = value;
            return;
        }
        var site = CallSite<Func<CallSite, object, object, object>>.Create(Binder.SetMember(CSharpBinderFlags.None, name, null, [Argument, Argument]));
        site.Target(site, target, value);
    }
}
