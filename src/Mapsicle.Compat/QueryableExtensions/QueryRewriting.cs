using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.QueryableExtensions.Impl;

/// <summary>Replaces variables captured by the configuration with the values passed to ProjectTo.</summary>
internal sealed class QueryParameters : ExpressionVisitor
{
    private const string VisualBasicPrefix = "$VB$Local_";
    private readonly Func<string, Expression> _find;

    private QueryParameters(Func<string, Expression> find) => _find = find;

    internal static LambdaExpression Set(object parameters, LambdaExpression lambda)
    {
        Func<string, Expression> find = parameters is IDictionary<string, object> dictionary
            ? name => dictionary.TryGetValue(name, out var value) ? Constant(value) : null
            : name => parameters.GetType().GetProperty(name) is { } property ? Property(Constant(parameters), property) : null;
        return (LambdaExpression)new QueryParameters(find).Visit(lambda);
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        // A captured variable is a field of a class the compiler generated.
        if (!node.Member.DeclaringType.Has<CompilerGeneratedAttribute>())
        {
            return base.VisitMember(node);
        }
        var name = node.Member.Name;
        var value = _find(name) ?? (name.StartsWith(VisualBasicPrefix, StringComparison.Ordinal) ? _find(name.Substring(VisualBasicPrefix.Length)) : null);
        return value == null ? base.VisitMember(node) : value.To(node.Type);
    }
}

/// <summary>
/// Makes a query give a default where an object on the way is null, for providers that run it in
/// memory. A database does this by itself.
/// </summary>
internal sealed class NullSafeQuery : ExpressionVisitor
{
    private static readonly ConcurrentDictionary<Type, Expression> EmptyCollections = new();

    internal static Expression Rewrite(Expression expression) => new NullSafeQuery().Visit(expression);

    protected override Expression VisitMember(MemberExpression node)
    {
        var target = Visit(node.Expression);
        return Guard(target, node.Type, node.Update);
    }

    protected override Expression VisitMethodCall(MethodCallExpression node)
    {
        var target = Visit(node.Object);
        var arguments = Visit(node.Arguments).ToArray();
        if (target == null && arguments.Length > 0 && node.Method.Has<ExtensionAttribute>())
        {
            return Guard(arguments[0], node.Type, first => node.Update(null, [first, .. arguments.Skip(1)]));
        }
        return Guard(target, node.Type, instance => node.Update(instance, arguments));
    }

    private static Expression Guard(Expression target, Type resultType, Func<Expression, Expression> use)
    {
        // The results of calls and constants are trusted, which keeps the query readable.
        if (target == null || target.NodeType is ExpressionType.Call or ExpressionType.Constant || !CanBeNull(target.Type))
        {
            return use(target);
        }
        if (EmptyCollections.GetOrAdd(target.Type, EmptyCollection) is { } empty)
        {
            return use(Coalesce(target, empty));
        }
        Expression missing = CanBeNull(resultType) ? Constant(null, resultType) : Default(resultType);
        return Condition(Equal(target, Constant(null, target.Type)), missing, use(target));
    }

    private static Expression EmptyCollection(Type type)
    {
        if (type.IsArray)
        {
            return NewArrayInit(type.GetElementType());
        }
        if (!type.IsConstructedGenericType || type.GenericTypeArguments.Length != 1)
        {
            return null;
        }
        return new[] { typeof(List<>), typeof(HashSet<>) }.Select(definition => definition.MakeGenericType(type.GenericTypeArguments))
            .Where(type.IsAssignableFrom).Select(collection => Convert(New(collection), type)).FirstOrDefault();
    }

    private static bool CanBeNull(Type type) => !type.IsValueType || type.IsNullableType();
}
