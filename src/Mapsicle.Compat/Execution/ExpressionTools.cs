using System.Runtime.CompilerServices;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>One step of a member chain: the member, the access itself and what it was read from.</summary>
public readonly record struct Member(Expression Expression, MemberInfo MemberInfo, Expression Target);

/// <summary>Small pieces every plan is put together from.</summary>
internal static class ExpressionTools
{
    internal static readonly ParameterExpression Context = Parameter(typeof(ResolutionContext), "context");
    internal static readonly Expression Null = Constant(null, typeof(object));
    internal static readonly MethodInfo ObjectToString = typeof(object).GetMethod(nameof(ToString));

    internal static Expression To(this Expression expression, Type type) => expression.Type == type ? expression : Convert(expression, type);

    internal static Expression Boxed(this Expression expression) => expression.Type.IsValueType ? Convert(expression, typeof(object)) : expression;

    internal static bool IsDefault(this Expression expression) => expression.NodeType == ExpressionType.Default;

    /// <summary>
    /// <paramref name="then"/> when the value is null, otherwise <paramref name="else"/>. A value
    /// that cannot be null gives <paramref name="else"/> with no test emitted.
    /// </summary>
    internal static Expression IfNull(this Expression value, Expression then, Expression @else)
    {
        if (!value.Type.IsValueType)
        {
            return value.IsDefault() ? then : Condition(ReferenceEqual(value, Null), then, @else.To(then.Type));
        }
        return value.Type.IsNullableType() ? Condition(Property(value, "HasValue"), @else.To(then.Type), then) : @else;
    }

    /// <summary>The lambda's body with its parameters replaced, in order. Extra values are ignored.</summary>
    internal static Expression Inline(this LambdaExpression lambda, params Expression[] values) => Substitute(lambda, values, convert: false);

    /// <summary>As <see cref="Inline"/>, converting each value to the type the parameter declares.</summary>
    internal static Expression InlineConverted(this LambdaExpression lambda, params Expression[] values) => Substitute(lambda, values, convert: true);

    private static Expression Substitute(LambdaExpression lambda, Expression[] values, bool convert)
    {
        var replacements = new Dictionary<Expression, Expression>();
        for (var index = 0; index < Math.Min(values.Length, lambda.Parameters.Count); index++)
        {
            var parameter = lambda.Parameters[index];
            replacements[parameter] = convert ? values[index].To(parameter.Type) : values[index];
        }
        return new Replacer(replacements).Visit(lambda.Body);
    }

    internal static Expression Replace(this Expression expression, Expression old, Expression replacement) =>
        new Replacer(new() { [old] = replacement }).Visit(expression);

    private sealed class Replacer(Dictionary<Expression, Expression> replacements) : ExpressionVisitor
    {
        public override Expression Visit(Expression node) =>
            node != null && replacements.TryGetValue(node, out var replacement) ? replacement : base.Visit(node);
    }

    /// <summary>Reads the members one after another, starting from the target.</summary>
    internal static Expression Read(this IEnumerable<MemberInfo> members, Expression target)
    {
        foreach (var member in members)
        {
            target = member switch
            {
                PropertyInfo property => Property(target, property),
                FieldInfo field => Field(target, field),
                MethodInfo { IsStatic: true } extension => Call(extension, target),
                MethodInfo method => Call(target, method),
                _ => throw new ArgumentOutOfRangeException(nameof(members), member, "Unexpected member."),
            };
        }
        return target;
    }

    internal static LambdaExpression ToLambda(this MemberInfo[] members)
    {
        var source = Parameter(members[0] is MethodInfo { IsStatic: true } extension ? extension.FirstParameterType() : members[0].DeclaringType, "source");
        return Lambda(members.Read(source), source);
    }

    /// <summary>The member a one step selector reads, or null for anything longer.</summary>
    internal static MemberInfo SingleMember(this LambdaExpression lambda) =>
        lambda?.Body is MemberExpression access && access.Expression == lambda.Parameters[0] ? access.Member : null;

    /// <summary>
    /// The accesses making up a chain, outermost read first: <c>x.A.Get().B</c> gives A, Get, B.
    /// Stops at the first thing that is neither a member, a method call nor an extension call.
    /// </summary>
    internal static List<Member> ReadChain(this Expression expression)
    {
        var chain = new List<Member>();
        while (expression != null && Step(expression) is { MemberInfo: not null } step)
        {
            chain.Add(step);
            expression = step.Target;
        }
        chain.Reverse();
        return chain;

        static Member Step(Expression expression) => expression switch
        {
            MemberExpression { Expression: { } target } access => new(access, access.Member, target),
            MethodCallExpression { Object: { } target } call => new(call, call.Method, target),
            MethodCallExpression { Object: null, Arguments.Count: > 0 } call when call.Method.Has<ExtensionAttribute>() => new(call, call.Method, call.Arguments[0]),
            _ => default,
        };
    }

    /// <summary>
    /// Rewrites a chain so that a null anywhere before its last step gives a default instead of
    /// throwing. Each step is read once, into a local.
    /// </summary>
    /// <param name="expression">The chain, rooted at a parameter or local.</param>
    /// <param name="fallback">What a null yields, used when its type fits.</param>
    /// <param name="targetType">The type being filled. A nullable one turns a missing value into null rather than zero.</param>
    /// <param name="rootCanBeNull">True for an included child object, which may be missing. The source of a map never is.</param>
    internal static Expression NullSafe(this Expression expression, Expression fallback = null, Type targetType = null, bool rootCanBeNull = false)
    {
        var chain = expression.ReadChain();
        if (chain.Count < (rootCanBeNull ? 1 : 2) || chain[0].Target is not ParameterExpression root)
        {
            return expression;
        }
        var resultType = targetType != null && targetType != expression.Type && Nullable.GetUnderlyingType(targetType) == expression.Type ? targetType : expression.Type;
        var missing = fallback is { NodeType: ExpressionType.Default } && fallback.Type == resultType ? fallback : Default(resultType);
        var locals = new List<ParameterExpression>();
        var result = Build(0, root, rootCanBeNull);
        return locals.Count == 0 ? result : Block(locals, result);

        Expression Build(int index, Expression target, bool targetCanBeNull)
        {
            var access = Retarget(chain[index].Expression, target);
            Expression value;
            if (index == chain.Count - 1)
            {
                value = access.To(resultType);
            }
            else
            {
                var local = Variable(access.Type, root.Name + chain[index].MemberInfo.Name);
                locals.Add(local);
                value = Block(Assign(local, access), Build(index + 1, local, targetCanBeNull: true));
            }
            return targetCanBeNull ? target.IfNull(missing, value) : value;
        }

        static Expression Retarget(Expression access, Expression target)
        {
            switch (access)
            {
                case MemberExpression member:
                    return member.Update(target);
                case MethodCallExpression { Object: null } extension:
                    var arguments = extension.Arguments.ToArray();
                    arguments[0] = target;
                    return Call(extension.Method, arguments);
                default:
                    var call = (MethodCallExpression)access;
                    return Call(target, call.Method, call.Arguments);
            }
        }
    }

    // Looked up by exact name because Expression.Call(string) matches without case and is slow.
    internal static Expression CallMethod(Expression target, string name, params Expression[] arguments) =>
        Call(target, target.Type.GetInheritedMethod(name), arguments);

    internal static MethodInfo Method(Type owner, string name) =>
        owner.GetMethod(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        ?? throw new ArgumentOutOfRangeException(nameof(name), name, $"No method on {owner}.");
}

/// <summary>
/// The parts of plan building a custom <see cref="AutoMapper.Internal.Mappers.IObjectMapper"/> can call.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ExpressionBuilder
{
    public static readonly ParameterExpression ContextParameter = ExpressionTools.Context;

    public static Expression ToType(Expression expression, Type type) => expression.To(type);
    public static Expression ToObject(this Expression expression) => expression.Boxed();
    public static Expression ReplaceParameters(this LambdaExpression lambda, Expression newParameter) => lambda.Inline(newParameter);
    public static Expression IfNullElse(this Expression expression, Expression then, Expression @else) => expression.IfNull(then, @else);

    /// <summary>Makes a chain of reads give a default where something on the way is null.</summary>
    public static Expression NullCheck(this Expression expression, IGlobalConfiguration configuration, MemberMap memberMap = null, Expression defaultValue = null,
        IncludedMember includedMember = null) =>
        expression.NullSafe(defaultValue, memberMap?.DestinationType, rootCanBeNull: (includedMember ?? memberMap?.IncludedMember) != null);

    public static MemberInfo GetMember(this LambdaExpression lambda) => lambda.SingleMember();
    public static MemberInfo[] GetMembersChain(this LambdaExpression lambda) => [.. lambda.Body.ReadChain().Select(step => step.MemberInfo)];

    /// <summary>The accesses a chain starts with that read a property or a field, the first read first.</summary>
    public static IEnumerable<MemberExpression> GetMemberExpressions(this Expression expression) => expression is MemberExpression
        ? expression.ReadChain().Select(step => step.Expression as MemberExpression).TakeWhile(member => member != null)
        : [];

    /// <summary>Whether the lambda only reads properties and fields, one from another.</summary>
    public static bool IsMemberPath(this LambdaExpression lambda, out Stack<Member> members)
    {
        var chain = lambda.Body.ReadChain();
        members = new(Enumerable.Reverse(chain));
        return chain.Count > 0 && chain.TrueForAll(step => step.Expression is MemberExpression);
    }

    /// <summary>Builds the expression mapping one value, whether a type map or a built in mapper handles it.</summary>
    public static Expression MapExpression(this IGlobalConfiguration configuration, ProfileMap profileMap, TypePair typePair, Expression source,
        MemberMap memberMap = null, Expression destination = null) =>
        ValueMapping.Build((MapperConfiguration)configuration, profileMap, typePair, source, memberMap, destination);
}
