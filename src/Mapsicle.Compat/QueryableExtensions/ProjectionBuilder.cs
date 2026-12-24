using System.Collections.Concurrent;
using static System.Linq.Expressions.Expression;

namespace AutoMapper.QueryableExtensions.Impl;

/// <summary>Builds the expressions ProjectTo hands to a query provider: object initialisers all the way down.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ProjectionBuilder(IGlobalConfiguration configuration, IProjectionMapper[] projectionMappers) : IProjectionBuilder
{
    private readonly IGlobalConfiguration _configuration = configuration;
    private readonly ConcurrentDictionary<ProjectionRequest, Lazy<QueryExpressions>> _cache = new();

    internal static List<IProjectionMapper> DefaultProjectionMappers() =>
        [new AssignableProjectionMapper(), new EnumerableProjectionMapper(), new NullableSourceProjectionMapper(), new StringProjectionMapper(), new EnumProjectionMapper()];

    public QueryExpressions GetProjection(Type sourceType, Type destinationType, object parameters, MemberPath[] membersToExpand)
    {
        var request = new ProjectionRequest(sourceType, destinationType, membersToExpand, []);
        var projection = _cache.GetOrAdd(request, key => new Lazy<QueryExpressions>(() => CreateOuterProjection(key))).Value;
        var guardNulls = _configuration.EnableNullPropagationForQueryMapping;
        return parameters == null && !guardNulls ? projection : projection.Prepare(guardNulls, parameters);
    }

    public QueryExpressions CreateProjection(in ProjectionRequest request, LetPropertyMaps letPropertyMaps)
    {
        var typeMap = FindTypeMap(request);
        return CreateProjection(request, letPropertyMaps, typeMap, DerivedMaps(typeMap));
    }

    private QueryExpressions CreateOuterProjection(ProjectionRequest request)
    {
        var typeMap = FindTypeMap(request);
        var derivedMaps = DerivedMaps(typeMap);
        var letPropertyMaps = derivedMaps.Length > 0
            ? new LetPropertyMaps(_configuration, MemberPath.Empty, [])
            : new SubQueryPropertyMaps(_configuration, MemberPath.Empty, []);
        return CreateProjection(request, letPropertyMaps, typeMap, derivedMaps);
    }

    internal QueryExpressions CreateProjection(in ProjectionRequest request, LetPropertyMaps letPropertyMaps, TypeMap typeMap, TypeMap[] derivedMaps)
    {
        var source = Parameter(request.SourceType, "dto" + request.SourceType.Name);
        var projection = ProjectObject(request, letPropertyMaps, typeMap, derivedMaps, source);
        return letPropertyMaps.Count > 0
            ? letPropertyMaps.GetSubQueryExpression(this, projection, typeMap, request, source)
            : new(projection, source);
    }

    private TypeMap FindTypeMap(in ProjectionRequest request) => _configuration.ResolveTypeMap(request.SourceType, request.DestinationType)
        ?? throw TypeMap.MissingMapException(request.SourceType, request.DestinationType);

    private TypeMap[] DerivedMaps(TypeMap typeMap) => _configuration.GetIncludedTypeMaps([.. typeMap.IncludedDerivedTypes
        .Where(types => types.SourceType != typeMap.SourceType && !types.DestinationType.IsAbstract)
        .GroupBy(types => types.SourceType).Select(sameSource => sameSource.First())]);

    /// <summary>The projection, testing first for each derived type that has a map of its own.</summary>
    private Expression ProjectObject(in ProjectionRequest request, LetPropertyMaps letPropertyMaps, TypeMap typeMap, TypeMap[] derivedMaps, Expression source)
    {
        // Only a limit set very high on a type that contains itself gets this deep.
        StackRoom.Ensure(request.SourceType, request.DestinationType);
        var projection = derivedMaps.Length > 0 && typeMap.DestinationType.IsAbstract
            ? Default(typeMap.DestinationType)
            : new ObjectProjection(this, request, letPropertyMaps, typeMap, source).Build();
        foreach (var derivedMap in derivedMaps)
        {
            var derivedRequest = request.InnerRequest(derivedMap.SourceType, derivedMap.DestinationType);
            var derived = new ObjectProjection(this, derivedRequest, letPropertyMaps, derivedMap, TypeAs(source, derivedMap.SourceType)).Build();
            projection = Condition(TypeIs(source, derivedMap.SourceType), derived, projection, projection.Type);
        }
        return projection;
    }

    /// <summary>One object initialiser.</summary>
    private sealed class ObjectProjection(ProjectionBuilder builder, ProjectionRequest request, LetPropertyMaps letPropertyMaps, TypeMap typeMap, Expression source)
    {
        private int _depth;

        /// <summary>The initialiser, or null when the depth limit is reached and null is allowed.</summary>
        internal Expression Build()
        {
            if (typeMap.CustomMapExpression is { } custom)
            {
                return custom.Inline(source);
            }
            _depth = letPropertyMaps.IncrementDepth(request);
            var bindings = new List<MemberBinding>();
            if (typeMap.MaxDepth > 0 && _depth >= typeMap.MaxDepth)
            {
                if (typeMap.Profile.AllowNullDestinationValues)
                {
                    return null;
                }
            }
            else
            {
                foreach (var propertyMap in typeMap.PropertyMaps.Where(IsProjected))
                {
                    if (ProjectMember(propertyMap) is { } value)
                    {
                        bindings.Add(Bind(propertyMap.DestinationMember, value));
                    }
                }
            }
            return MemberInit(Construct(), bindings);
        }

        private bool IsProjected(PropertyMap propertyMap) =>
            propertyMap.CanResolveValue && propertyMap.CanBeSet && !typeMap.ConstructorParameterMatches(propertyMap.DestinationName);

        private NewExpression Construct()
        {
            if (typeMap.CustomCtorExpression is { } construct)
            {
                return (NewExpression)construct.Inline(source);
            }
            return typeMap.ConstructorMapping
                ? New(typeMap.ConstructorMap.Ctor, typeMap.ConstructorMap.CtorParams.Select(parameter =>
                    ProjectMember(parameter, parameter.DefaultValue()) ?? Default(parameter.DestinationType)))
                : New(typeMap.DestinationType);
        }

        private Expression ProjectMember(MemberMap memberMap, Expression defaultSource = null)
        {
            var projection = new MemberProjection(memberMap);
            letPropertyMaps.Push(projection);
            var expand = memberMap.ExplicitExpansion != true || request.ShouldExpand(letPropertyMaps.GetCurrentPath());
            var value = expand ? ProjectMember(memberMap, projection, defaultSource) : null;
            letPropertyMaps.Pop();
            return value;
        }

        private Expression ProjectMember(MemberMap memberMap, MemberProjection projection, Expression defaultSource)
        {
            var memberTypeMap = builder._configuration.ResolveTypeMap(memberMap.SourceType, memberMap.DestinationType);
            var value = ResolveSource(memberMap, projection, memberTypeMap != null, defaultSource);
            projection.Expression ??= value;
            var memberRequest = request.InnerRequest(value.Type, memberMap.DestinationType);
            if (memberRequest.AlreadyExists && _depth >= builder._configuration.RecursiveQueriesMaxDepth)
            {
                return null;
            }
            Expression mapped;
            if (memberTypeMap == null)
            {
                mapped = FindMapper(memberMap, value.Type).Project(builder._configuration, memberRequest, value, letPropertyMaps);
            }
            else
            {
                mapped = builder.ProjectObject(memberRequest, letPropertyMaps, memberTypeMap, builder.DerivedMaps(memberTypeMap), value);
                // A missing object gives null, instead of an object read from a row of nulls.
                if (mapped != null && memberTypeMap.CustomMapExpression == null && memberMap.AllowsNullDestinationValues
                    && value is not ParameterExpression && !value.Type.IsCollection())
                {
                    mapped = value.IfNull(Default(mapped.Type), mapped);
                }
            }
            return mapped == null ? null : memberMap.Transform(mapped);
        }

        private Expression ResolveSource(MemberMap memberMap, MemberProjection projection, bool hasTypeMap, Expression defaultSource)
        {
            var childObject = memberMap.IncludedMember?.ProjectToCustomSource;
            var value = memberMap.CustomMapExpression is { } mapFrom ? FromExpression(mapFrom)
                : memberMap.SourceMembers.Length > 0 ? memberMap.ChainSourceMembers(Owner())
                : defaultSource ?? throw CannotMap(memberMap, request.SourceType);
            return memberMap.NullSubstitute != null && value is MemberExpression && (value.Type.IsNullableType() || value.Type == typeof(string))
                ? memberMap.SubstituteNull(value)
                : value;

            // An expression used for several members is evaluated once, by a subquery of its own.
            Expression FromExpression(LambdaExpression expression)
            {
                if (!hasTypeMap || letPropertyMaps.IsDefault || expression.IsMemberPath(out _) || expression.Body is ParameterExpression)
                {
                    return expression.Inline(Owner());
                }
                var whole = childObject == null ? expression : IncludedMember.Chain(childObject, expression);
                projection.Expression = whole;
                return letPropertyMaps.GetSubQueryMarker(whole);
            }

            Expression Owner() => childObject == null ? source
                : childObject.IsMemberPath(out _) || letPropertyMaps.IsDefault ? childObject.Inline(source)
                : letPropertyMaps.GetSubQueryMarker(childObject);
        }

        private IProjectionMapper FindMapper(MemberMap memberMap, Type sourceType)
        {
            var types = memberMap.Types();
            return Array.Find(builder.Mappers, mapper => mapper.IsMatch(types)) ?? throw CannotMap(memberMap, sourceType);
        }

        private static AutoMapperMappingException CannotMap(MemberMap memberMap, Type sourceType) => new(
            $"Unable to create a map expression from {memberMap.SourceMember?.DeclaringType?.Name}.{memberMap.SourceMember?.Name} ({sourceType}) to {memberMap.DestinationType.Name}.{memberMap.DestinationName} ({memberMap.DestinationType})",
            null, memberMap);
    }

    private IProjectionMapper[] Mappers { get; } = projectionMappers;
}
