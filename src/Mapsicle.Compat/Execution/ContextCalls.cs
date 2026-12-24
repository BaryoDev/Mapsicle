using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Calls a plan makes on the context of the running map.</summary>
internal static class ContextCalls
{
    private static readonly MethodInfo CreateInstanceMethod = Method(nameof(ResolutionContext.CreateInstance));
    private static readonly MethodInfo MapMethod = Method(nameof(ResolutionContext.MapInternal));
    private static readonly MethodInfo OverTypeDepthMethod = Method(nameof(ResolutionContext.OverTypeDepth));
    private static readonly MethodInfo IncrementTypeDepthMethod = Method(nameof(ResolutionContext.IncrementTypeDepth));
    private static readonly MethodInfo DecrementTypeDepthMethod = Method(nameof(ResolutionContext.DecrementTypeDepth));
    private static readonly MethodInfo CacheDestinationMethod = Method(nameof(ResolutionContext.CacheDestination));
    private static readonly MethodInfo GetDestinationMethod = Method(nameof(ResolutionContext.GetDestination));
    private static readonly Expression OwnContext = Call(Method(nameof(ResolutionContext.CheckContext)), ExpressionTools.Context);

    /// <summary>Creates a resolver, converter or action with the service constructor of this call.</summary>
    internal static Expression CreateInstance(Type type) => Call(ExpressionTools.Context, CreateInstanceMethod, Constant(type));

    /// <summary>Maps a value again from the top, choosing the map by the types it has at run time.</summary>
    internal static Expression Map(TypePair types, Expression source, Expression destination, MemberMap memberMap) => Call(ExpressionTools.Context,
        MapMethod.MakeGenericMethod(types.SourceType, types.DestinationType), source, destination, Constant(memberMap, typeof(MemberMap)));

    /// <summary>Gives the call a context of its own when this map keeps something in it, or null when it does not.</summary>
    internal static Expression EnsureOwnContext(TypeMap typeMap) => typeMap is { PreserveReferences: true } or { MaxDepth: > 0 } ? OwnContext : null;

    internal static Expression IsOverMaxDepth(TypeMap typeMap) =>
        typeMap is { MaxDepth: > 0 } ? Call(ExpressionTools.Context, OverTypeDepthMethod, Constant(typeMap)) : null;

    internal static Expression EnterDepth(TypeMap typeMap) => Call(ExpressionTools.Context, IncrementTypeDepthMethod, Constant(typeMap));
    internal static Expression LeaveDepth(TypeMap typeMap) => Call(ExpressionTools.Context, DecrementTypeDepthMethod, Constant(typeMap));

    internal static Expression RememberDestination(Expression source, Expression destination) =>
        Call(ExpressionTools.Context, CacheDestinationMethod, source.Boxed(), Constant(destination.Type), destination.Boxed());

    internal static Expression RecallDestination(Expression source, Type destinationType) =>
        Call(ExpressionTools.Context, GetDestinationMethod, source.Boxed(), Constant(destinationType));

    private static MethodInfo Method(string name) => ExpressionTools.Method(typeof(ResolutionContext), name);
}
