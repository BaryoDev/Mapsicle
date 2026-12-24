using static System.Linq.Expressions.Expression;

namespace AutoMapper.QueryableExtensions.Impl;

/// <summary>Where in the destination a projection has got to, and the subqueries it needs.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class LetPropertyMaps
{
    private readonly MemberPath _parentPath;
    private readonly Dictionary<ProjectionRequest, int> _depths;
    private protected readonly Stack<MemberProjection> _currentPath = new();

    protected internal LetPropertyMaps(IGlobalConfiguration configuration, MemberPath parentPath, Dictionary<ProjectionRequest, int> builtProjections) =>
        (Configuration, _parentPath, _depths) = (configuration, parentPath, builtProjections);

    public IGlobalConfiguration Configuration { get; }
    protected Dictionary<ProjectionRequest, int> BuiltProjections => _depths;

    /// <summary>How many subqueries have been asked for.</summary>
    public virtual int Count => 0;

    /// <summary>True when expressions are repeated where they are used instead of being moved to a subquery.</summary>
    public virtual bool IsDefault => true;

    public int IncrementDepth(in ProjectionRequest request) => _depths[request] = _depths.TryGetValue(request, out var depth) ? depth + 1 : 0;

    public void Push(MemberProjection memberProjection) => _currentPath.Push(memberProjection);
    public void Pop() => _currentPath.Pop();

    public MemberPath GetCurrentPath() => _parentPath.Concat(
        _currentPath.Reverse().Select(projection => (projection.MemberMap as PropertyMap)?.DestinationMember).Where(member => member != null));

    /// <summary>A stand in for the value, replaced once the subquery exists.</summary>
    public virtual Expression GetSubQueryMarker(LambdaExpression letExpression) => letExpression.Body;

    public virtual LetPropertyMaps New() => new(Configuration, GetCurrentPath(), BuiltProjections);

    public virtual QueryExpressions GetSubQueryExpression(ProjectionBuilder builder, Expression projection, TypeMap typeMap, in ProjectionRequest request,
        ParameterExpression instanceParameter) => default;
}

/// <summary>
/// Moves expressions used by a nested map into a first Select, so that a query such as the latest
/// order of a customer runs once rather than once for each property read from it.
/// </summary>
internal sealed class SubQueryPropertyMaps(IGlobalConfiguration configuration, MemberPath parentPath, Dictionary<ProjectionRequest, int> builtProjections)
    : LetPropertyMaps(configuration, parentPath, builtProjections)
{
    private readonly List<SubQuery> _subQueries = [];

    public override int Count => _subQueries.Count;
    public override bool IsDefault => false;
    public override LetPropertyMaps New() => new SubQueryPropertyMaps(Configuration, GetCurrentPath(), BuiltProjections);

    public override Expression GetSubQueryMarker(LambdaExpression letExpression)
    {
        var subQuery = new SubQuery([.. _currentPath.Reverse()], letExpression);
        if (_subQueries.Find(subQuery.IsSameAs) is { } existing)
        {
            return existing.Marker;
        }
        _subQueries.Add(subQuery);
        return subQuery.Marker;
    }

    public override QueryExpressions GetSubQueryExpression(ProjectionBuilder builder, Expression projection, TypeMap typeMap, in ProjectionRequest request,
        ParameterExpression instanceParameter)
    {
        // The first Select gives a type with one property for each subquery and one for each source
        // member that is used directly.
        var properties = _subQueries.Select(subQuery => subQuery.Property).Concat(MembersOf.Read(projection, instanceParameter));
        var firstType = ProxyGenerator.GetSimilarType(typeof(object), properties);
        var firstMap = new TypeMap(request.SourceType, firstType, typeMap.Profile, null);
        var second = Parameter(firstType, "dtoLet");
        foreach (var subQuery in _subQueries)
        {
            var property = firstType.GetProperty(subQuery.Property.Name);
            var body = subQuery.Expression.Inline(subQuery.SourceFrom(instanceParameter));
            firstMap.FindOrCreatePropertyMapFor(property, subQuery.Property.Type).MapFrom(Lambda(body, instanceParameter));
            projection = projection.Replace(subQuery.Marker, Property(second, property));
        }
        projection = new MembersOf(instanceParameter, second).Visit(projection);
        var first = builder.CreateProjection(request, base.New(), firstMap, []);
        return new(Lambda(projection, second), first.Projection);
    }

    private sealed class SubQuery(MemberProjection[] path, LambdaExpression expression)
    {
        internal LambdaExpression Expression { get; } = expression;

        // Not a bare Default, which null checks around it would recognise as null and drop.
        internal Expression Marker { get; } = Convert(Default(expression.Body.Type), expression.Body.Type);

        internal PropertyDescription Property { get; } = new("__" + string.Join("#", path.Select(member => member.MemberMap.DestinationName)), expression.Body.Type);

        internal bool IsSameAs(SubQuery other) => Expression == other.Expression && Path.Length == other.Path.Length
            && Path.Take(Path.Length - 1).Zip(other.Path, (left, right) => left.MemberMap == right.MemberMap).All(same => same);

        private MemberProjection[] Path { get; } = path;

        /// <summary>The object the expression reads from, following the members above it.</summary>
        internal Expression SourceFrom(Expression source)
        {
            foreach (var member in Path.Take(Path.Length - 1))
            {
                source = member.Expression is LambdaExpression lambda ? lambda.Inline(source) : member.Expression;
            }
            return source;
        }
    }

    /// <summary>Finds the members read directly from one object, or makes them read another.</summary>
    private sealed class MembersOf(Expression target, Expression replacement = null) : ExpressionVisitor
    {
        private readonly List<MemberInfo> _members = [];

        internal static IEnumerable<PropertyDescription> Read(Expression expression, Expression target)
        {
            var visitor = new MembersOf(target);
            visitor.Visit(expression);
            return visitor._members.Select(member => new PropertyDescription(member.Name, member.GetMemberType()));
        }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Expression != target)
            {
                return base.VisitMember(node);
            }
            _members.TryAdd(node.Member);
            return replacement == null ? node : PropertyOrField(replacement, node.Member.Name);
        }
    }
}
