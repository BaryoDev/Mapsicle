namespace AutoMapper.QueryableExtensions.Impl;

[EditorBrowsable(EditorBrowsableState.Never)]
public interface IProjectionBuilder
{
    QueryExpressions GetProjection(Type sourceType, Type destinationType, object parameters, MemberPath[] membersToExpand);
    QueryExpressions CreateProjection(in ProjectionRequest request, LetPropertyMaps letPropertyMaps);
}

/// <summary>Projects pairs of types that have no map of their own.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IProjectionMapper
{
    bool IsMatch(TypePair context);
    Expression Project(IGlobalConfiguration configuration, in ProjectionRequest request, Expression resolvedSource, LetPropertyMaps letPropertyMaps);
}

/// <summary>A pair being projected, and those it was reached through.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[DebuggerDisplay("{SourceType.Name}, {DestinationType.Name}")]
public readonly record struct ProjectionRequest(Type SourceType, Type DestinationType, MemberPath[] MembersToExpand, ICollection<ProjectionRequest> PreviousRequests)
{
    public bool AlreadyExists => PreviousRequests.Contains(this);

    public ProjectionRequest InnerRequest(Type sourceType, Type destinationType)
    {
        var previousRequests = PreviousRequests.ToList();
        previousRequests.TryAdd(this);
        return new(sourceType, destinationType, MembersToExpand, previousRequests);
    }

    /// <summary>Whether the path, or something below it, was asked for by name.</summary>
    public bool ShouldExpand(MemberPath currentPath) => Array.Exists(MembersToExpand, member => member.StartsWith(currentPath));

    public bool Equals(ProjectionRequest other) =>
        SourceType == other.SourceType && DestinationType == other.DestinationType && MembersToExpand.SequenceEqual(other.MembersToExpand);

    public override int GetHashCode() =>
        Compatibility.Combine(Compatibility.Combine(SourceType.GetHashCode(), DestinationType.GetHashCode()), Compatibility.Hash(MembersToExpand));
}

/// <summary>A projection, and the one that runs before it when a subquery has to be evaluated once.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct QueryExpressions(LambdaExpression Projection, LambdaExpression LetClause = null)
{
    public QueryExpressions(Expression projection, ParameterExpression parameter) : this(projection == null ? null : Expression.Lambda(projection, parameter)) { }

    /// <summary>True when the recursion limit was reached and there is nothing to project.</summary>
    public bool Empty => Projection == null;

    public T Chain<T>(T source, Func<T, LambdaExpression, T> select) => select(LetClause == null ? source : select(source, LetClause), Projection);

    internal QueryExpressions Prepare(bool guardNulls, object parameters)
    {
        return new(Apply(Projection), Apply(LetClause));

        LambdaExpression Apply(LambdaExpression lambda)
        {
            var result = lambda == null || parameters == null ? lambda : QueryParameters.Set(parameters, lambda);
            return guardNulls ? (LambdaExpression)NullSafeQuery.Rewrite(result) : result;
        }
    }
}

/// <summary>A member being projected and, once it is known, the expression its value comes from.</summary>
public sealed record MemberProjection(MemberMap MemberMap)
{
    public Expression Expression { get; set; }
}
