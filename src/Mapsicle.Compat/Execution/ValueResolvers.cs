using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Builds the expression that finds the source value of one member.</summary>
public interface IValueResolver
{
    Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember);

    /// <summary>The one source member read, which validation of the source counts as used, or null.</summary>
    MemberInfo GetSourceMember(MemberMap memberMap);

    Type ResolvedType { get; }
#if NETSTANDARD2_0
    string SourceMemberName { get; }
    LambdaExpression ProjectToExpression { get; }
#else
    string SourceMemberName => null;

    /// <summary>The expression ProjectTo uses, or null when a query cannot use this resolver.</summary>
    LambdaExpression ProjectToExpression => null;
#endif
}

internal static class ValueResolverExtensions
{
    /// <summary>The resolver for a closed map inheriting from a map configured on open types.</summary>
    internal static IValueResolver CloseFor(this IValueResolver resolver, TypeMap typeMap) => resolver is MemberPathResolver path ? path.CloseGenerics(typeMap) : resolver;
}

/// <summary>Reads a path of members named in a string.</summary>
public sealed class MemberPathResolver(MemberInfo[] members) : IValueResolver
{
    private readonly MemberInfo[] _members = members;

    public Type ResolvedType => _members[_members.Length - 1].GetMemberType();
    public string SourceMemberName => null;
    public LambdaExpression ProjectToExpression => _members.ToLambda();
    public MemberInfo GetSourceMember(MemberMap memberMap) => _members.Length == 1 ? _members[0] : null;

    public Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember) =>
        memberMap.ReadPath(_members, source, destinationMember);

    public IValueResolver CloseGenerics(TypeMap typeMap) => _members[0].DeclaringType.ContainsGenericParameters
        ? new MemberPathResolver(ReflectionHelper.GetMemberPath(typeMap.SourceType, Array.ConvertAll(_members, member => member.Name), typeMap))
        : this;
}

/// <summary>Calls a function given to MapFrom.</summary>
public sealed class FuncResolver(LambdaExpression lambda) : IValueResolver
{
    public LambdaExpression Lambda { get; } = lambda;
    public Type ResolvedType => Lambda.ReturnType;
    public string SourceMemberName => null;
    public LambdaExpression ProjectToExpression => null;
    public MemberInfo GetSourceMember(MemberMap memberMap) => null;

    public Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember) =>
        Lambda.InlineConverted(source, destination, destinationMember, ExpressionTools.Context);
}

/// <summary>Evaluates an expression given to MapFrom, giving a default when something in it is null.</summary>
public sealed class ExpressionResolver(LambdaExpression lambda) : IValueResolver
{
    public LambdaExpression Lambda { get; } = lambda;
    public Type ResolvedType => Lambda.ReturnType;
    public string SourceMemberName => null;
    public LambdaExpression ProjectToExpression => Lambda;
    public MemberInfo GetSourceMember(MemberMap memberMap) => Lambda.SingleMember();

    public Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember)
    {
        var value = Lambda.Inline(source);
        var nullSafe = value.NullSafe(destinationMember, memberMap.DestinationType, rootCanBeNull: memberMap.IncludedMember != null);
        if (nullSafe != value || CannotMeetNull(value))
        {
            return nullSafe;
        }
        // Anything else is not a plain chain that can be tested step by step.
        var missing = Default(value.Type);
        return TryCatch(value, Catch(typeof(NullReferenceException), missing), Catch(typeof(ArgumentNullException), missing));
    }

    // Reading a constant, or one member of the source, cannot fail for a null along the way.
    private static bool CannotMeetNull(Expression value) => value is ConstantExpression or ParameterExpression
        or MemberExpression { Member: FieldInfo, Expression: ParameterExpression };
}

/// <summary>What resolvers and converters written as classes have in common.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ValueResolverConfig
{
    private protected ValueResolverConfig(Type concreteType, Type interfaceType, string sourceMemberName) =>
        (ConcreteType, InterfaceType, SourceMemberName) = (concreteType, interfaceType, sourceMemberName);

    private protected ValueResolverConfig(object instance, Type interfaceType, string sourceMemberName) : this(null, interfaceType, sourceMemberName) =>
        Instance = Constant(instance);

    private protected Expression Instance { get; }
    public Type ConcreteType { get; }
    public Type InterfaceType { get; }
    public LambdaExpression SourceMemberLambda { get; init; }
    public string SourceMemberName { get; }
    public LambdaExpression ProjectToExpression => null;
    public Type ResolvedType => InterfaceType.GenericTypeArguments[InterfaceType.GenericTypeArguments.Length - 1];

    /// <summary>The source value handed to the class, or null when none was configured.</summary>
    private protected Expression ConfiguredSource(Expression source) =>
        SourceMemberLambda != null ? SourceMemberLambda.Inline(source) : SourceMemberName != null ? PropertyOrField(source, SourceMemberName) : null;
}

/// <summary>Calls an <see cref="IValueConverter{TSourceMember, TDestinationMember}"/>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ValueConverter : ValueResolverConfig, IValueResolver
{
    public ValueConverter(Type concreteType, Type interfaceType, string sourceMemberName) : base(concreteType, interfaceType, sourceMemberName) { }
    public ValueConverter(object instance, Type interfaceType, string sourceMemberName) : base(instance, interfaceType, sourceMemberName) { }

    public Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember)
    {
        var sourceMemberType = InterfaceType.GenericTypeArguments[0];
        var value = ConfiguredSource(source)
            ?? (memberMap.SourceMembers.Length > 0 ? memberMap.ReadSourceMembers(source, destinationMember) : Throw(MissingSource(), sourceMemberType));
        return Call((Instance ?? ContextCalls.CreateInstance(ConcreteType)).To(InterfaceType), InterfaceType.GetMethod("Convert"), value.To(sourceMemberType), ExpressionTools.Context);
    }

    public MemberInfo GetSourceMember(MemberMap memberMap) =>
        SourceMemberLambda != null ? SourceMemberLambda.SingleMember()
        : SourceMemberName == null && memberMap.SourceMembers.Length == 1 ? memberMap.SourceMembers[0] : null;

    private Expression MissingSource() => New(typeof(AutoMapperConfigurationException).GetConstructor([typeof(string)]),
        Constant($"Cannot find a source member to pass to the value converter of type {ConcreteType}. Configure a source member to map from."));
}

/// <summary>Calls an <see cref="IValueResolver{TSource, TDestination, TDestMember}"/> or <see cref="IMemberValueResolver{TSource, TDestination, TSourceMember, TDestMember}"/>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ClassValueResolver : ValueResolverConfig, IValueResolver
{
    public ClassValueResolver(Type concreteType, Type interfaceType, string sourceMemberName = null) : base(concreteType, interfaceType, sourceMemberName) { }
    public ClassValueResolver(object instance, Type interfaceType, string sourceMemberName = null) : base(instance, interfaceType, sourceMemberName) { }

    public Expression GetExpression(IGlobalConfiguration configuration, MemberMap memberMap, Expression source, Expression destination, Expression destinationMember)
    {
        var typeMap = memberMap.TypeMap;
        var sourceMember = ConfiguredSource(source);
        Expression[] values = sourceMember == null ? [source, destination, destinationMember] : [source, destination, sourceMember, destinationMember];
        var resolverInterface = InterfaceType.ContainsGenericParameters
            ? Close(sourceMember == null
                ? [typeMap.SourceType, typeMap.DestinationType, destinationMember.Type]
                : [typeMap.SourceType, typeMap.DestinationType, sourceMember.Type, destinationMember.Type])
            : InterfaceType;
        var arguments = values.Zip(resolverInterface.GenericTypeArguments, (value, type) => value.To(type)).Append(ExpressionTools.Context);
        var resolver = Instance ?? ContextCalls.CreateInstance(typeMap.MakeGenericType(ConcreteType));
        return Call(resolver.To(resolverInterface), resolverInterface.GetMethod("Resolve"), arguments);
    }

    public MemberInfo GetSourceMember(MemberMap memberMap) => SourceMemberLambda?.SingleMember();

    private Type Close(Type[] actual) => InterfaceType.GetGenericTypeDefinition().MakeGenericType(
        [.. InterfaceType.GenericTypeArguments.Zip(actual, (declared, type) => declared.ContainsGenericParameters ? type : declared)]);
}
