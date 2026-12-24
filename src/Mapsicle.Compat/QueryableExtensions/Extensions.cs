using AutoMapper.QueryableExtensions.Impl;

namespace AutoMapper.QueryableExtensions;

/// <summary>Projects queries, so that the provider reads only what the destination needs.</summary>
public static class Extensions
{
    private static readonly MethodInfo SelectMethod = typeof(Queryable).StaticGenericMethod(nameof(Queryable.Select), parametersCount: 2);

    /// <summary>Projects the query to <typeparamref name="TDestination"/> with the configured maps.</summary>
    /// <param name="source">The query.</param>
    /// <param name="configuration">The configuration holding the maps.</param>
    /// <param name="parameters">An object whose properties replace captured variables of the same name in the configuration.</param>
    /// <param name="membersToExpand">Members configured with ExplicitExpansion to include.</param>
    public static IQueryable<TDestination> ProjectTo<TDestination>(this IQueryable source, IConfigurationProvider configuration, object parameters,
        params Expression<Func<TDestination, object>>[] membersToExpand) =>
        (IQueryable<TDestination>)Project(source, typeof(TDestination), configuration, parameters, membersToExpand.Select(MemberVisitor.GetMemberPath));

    /// <inheritdoc cref="ProjectTo{TDestination}(IQueryable, IConfigurationProvider, object, Expression{Func{TDestination, object}}[])"/>
    public static IQueryable<TDestination> ProjectTo<TDestination>(this IQueryable source, IConfigurationProvider configuration,
        params Expression<Func<TDestination, object>>[] membersToExpand) => source.ProjectTo(configuration, null, membersToExpand);

    /// <inheritdoc cref="ProjectTo{TDestination}(IQueryable, IConfigurationProvider, object, Expression{Func{TDestination, object}}[])"/>
    public static IQueryable<TDestination> ProjectTo<TDestination>(this IQueryable source, IConfigurationProvider configuration,
        IDictionary<string, object> parameters, params string[] membersToExpand) =>
        (IQueryable<TDestination>)source.ProjectTo(typeof(TDestination), configuration, parameters, membersToExpand);

    /// <summary>Projects the query to a type known at run time.</summary>
    public static IQueryable ProjectTo(this IQueryable source, Type destinationType, IConfigurationProvider configuration) =>
        source.ProjectTo(destinationType, configuration, null);

    /// <inheritdoc cref="ProjectTo(IQueryable, Type, IConfigurationProvider)"/>
    public static IQueryable ProjectTo(this IQueryable source, Type destinationType, IConfigurationProvider configuration,
        IDictionary<string, object> parameters, params string[] membersToExpand) =>
        Project(source, destinationType, configuration, parameters, membersToExpand.Select(path => ReflectionHelper.GetMemberPath(destinationType, path)));

    private static IQueryable Project(IQueryable source, Type destinationType, IConfigurationProvider configuration, object parameters, IEnumerable<MemberInfo[]> membersToExpand) =>
        configuration.Internal().ProjectionBuilder
            .GetProjection(source.ElementType, destinationType, parameters, [.. membersToExpand.Select(path => new MemberPath(path))])
            .Chain(source, Select);

    private static IQueryable Select(IQueryable source, LambdaExpression lambda) => source.Provider.CreateQuery(
        Expression.Call(SelectMethod.MakeGenericMethod(source.ElementType, lambda.ReturnType), source.Expression, Expression.Quote(lambda)));
}

/// <summary>Collects the members a selector reads, going into the lambdas of calls such as Select.</summary>
public sealed class MemberVisitor : ExpressionVisitor
{
    private readonly List<MemberInfo> _members = [];

    public static MemberInfo[] GetMemberPath(Expression expression)
    {
        var visitor = new MemberVisitor();
        visitor.Visit(expression);
        return [.. visitor._members];
    }

    protected override Expression VisitMember(MemberExpression node)
    {
        _members.AddRange(node.ReadChain().TakeWhile(step => step.Expression is MemberExpression).Select(step => step.MemberInfo));
        return node;
    }
}
