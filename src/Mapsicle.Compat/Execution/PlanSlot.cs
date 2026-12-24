using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>
/// Holds the compiled plan of one type map, so that every plan containing the map calls it instead
/// of carrying a copy. It is compiled on first use.
/// </summary>
internal abstract class PlanSlot
{
    internal abstract Delegate Compiled { get; }
    internal abstract Expression Call(Expression source, Expression destination);

    internal static PlanSlot Create(TypeMap typeMap)
    {
        foreach (var type in new[] { typeMap.SourceType, typeMap.DestinationType })
        {
            if (type.ContainsGenericParameters)
            {
                throw new ArgumentException($"Type {type} is a generic type definition. Map to a closed type, such as List<int> rather than List<>.", nameof(typeMap));
            }
        }
        return (PlanSlot)Activator.CreateInstance(typeof(PlanSlot<,>).MakeGenericType(typeMap.SourceType, typeMap.DestinationType), typeMap);
    }
}

internal sealed class PlanSlot<TSource, TDestination> : PlanSlot
{
    private readonly TypeMap _typeMap;
    private readonly MemberExpression _run;

    public PlanSlot(TypeMap typeMap)
    {
        _typeMap = typeMap;
        _run = Field(Constant(this), nameof(Run));
        Run = CompileThenRun;
    }

    // Read by compiled plans on every call. Two threads can each compile it the first time, and
    // either result will do.
    public Func<TSource, TDestination, ResolutionContext, TDestination> Run;

    internal override Delegate Compiled => Run == CompileThenRun ? Compile() : Run;

    internal override Expression Call(Expression source, Expression destination) => Invoke(_run, source, destination, ExpressionTools.Context);

    private Func<TSource, TDestination, ResolutionContext, TDestination> Compile() =>
        Run = (Func<TSource, TDestination, ResolutionContext, TDestination>)_typeMap.MapExpression.Compile();

    private TDestination CompileThenRun(TSource source, TDestination destination, ResolutionContext context) => Compile()(source, destination, context);
}
