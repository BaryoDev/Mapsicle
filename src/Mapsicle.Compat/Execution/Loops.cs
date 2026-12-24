using System.Collections;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

internal static class Loops
{
    private static readonly MethodInfo MoveNextMethod = typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext));
    private static readonly MethodInfo DisposeMethod = typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose));

    /// <summary>Runs the body for each item, using the type's own enumerator so that a struct one is not boxed.</summary>
    internal static Expression ForEach(ParameterExpression item, Expression collection, Expression body) =>
        collection.Type.IsArray ? ForEachInArray(item, collection, body) : ForEachWithEnumerator(item, collection, body);

    private static Expression ForEachInArray(ParameterExpression item, Expression array, Expression body)
    {
        var index = Variable(typeof(int), "sourceArrayIndex");
        var done = Label("LoopBreak");
        return Block([index, item],
            Assign(index, Constant(0)),
            Loop(IfThenElse(LessThan(index, ArrayLength(array)),
                Block(Assign(item, ArrayIndex(array, index)), body, PostIncrementAssign(index)),
                Break(done)), done));
    }

    private static Expression ForEachWithEnumerator(ParameterExpression item, Expression collection, Expression body)
    {
        var getEnumerator = ExpressionTools.CallMethod(collection, nameof(IEnumerable.GetEnumerator));
        var enumerator = Variable(getEnumerator.Type, "enumerator");
        var done = Label("LoopBreak");
        var moveNext = enumerator.Type.IsInterface ? Call(enumerator, MoveNextMethod) : ExpressionTools.CallMethod(enumerator, nameof(IEnumerator.MoveNext));
        var current = Property(enumerator, enumerator.Type.GetInheritedProperty(nameof(IEnumerator.Current)));
        Expression loop = Loop(IfThenElse(moveNext, Block(Assign(item, current.To(item.Type)), body), Break(done)), done);
        return Block([enumerator, item], Assign(enumerator, getEnumerator), Disposing(enumerator, loop));
    }

    private static Expression Disposing(ParameterExpression enumerator, Expression loop)
    {
        if (typeof(IDisposable).IsAssignableFrom(enumerator.Type))
        {
            return TryFinally(loop, Call(enumerator, DisposeMethod));
        }
        if (enumerator.Type.IsValueType)
        {
            return loop;
        }
        var disposable = Variable(typeof(IDisposable), "disposableEnumerator");
        return TryFinally(loop, Block([disposable],
            Assign(disposable, TypeAs(enumerator, typeof(IDisposable))),
            IfThen(ReferenceNotEqual(disposable, ExpressionTools.Null), Call(disposable, DisposeMethod))));
    }
}
