namespace AutoMapper.Configuration;

/// <summary>What ForPath configured for a member of a child object.</summary>
public sealed class PathConfigurationExpression<TSource, TDestination, TMember>(LambdaExpression destinationExpression, MemberPath memberPath)
    : IPathConfigurationExpression<TSource, TDestination, TMember>, IPropertyMapConfiguration
{
    private readonly List<Action<PathMap>> _actions = [];

    public MemberPath MemberPath { get; } = memberPath;
    public MemberInfo DestinationMember => MemberPath.Last;
    public LambdaExpression SourceExpression { get; private set; }
#if NETSTANDARD2_0
    bool IPropertyMapConfiguration.Ignored => false;
#endif

    public void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceExpression) => MapFromUntyped(sourceExpression);

    public void MapFromUntyped(LambdaExpression sourceExpression)
    {
        SourceExpression = sourceExpression ?? throw new ArgumentNullException(nameof(sourceExpression),
            $"{nameof(sourceExpression)} may not be null when mapping {DestinationMember.Name} from {typeof(TSource)} to {typeof(TDestination)}.");
        _actions.Add(path => path.MapFrom(sourceExpression));
    }

    public void Ignore() => _actions.Add(path => path.Ignored = true);

    public void Condition(Func<ConditionParameters<TSource, TDestination, TMember>, bool> condition)
    {
        Expression<Func<TSource, TDestination, TMember, TMember, ResolutionContext, bool>> expression =
            (source, destination, value, member, context) => condition(new(source, destination, value, member, context));
        _actions.Add(path => path.Condition = expression);
    }

    public void Configure(TypeMap typeMap)
    {
        var path = typeMap.FindOrCreatePathMapFor(destinationExpression, MemberPath, typeMap);
        foreach (var action in _actions)
        {
            action(path);
        }
    }

    public LambdaExpression GetDestinationExpression() => destinationExpression;

    public IPropertyMapConfiguration Reverse() => Create(SourceExpression, destinationExpression);

    /// <summary>The configuration that writes <paramref name="source"/> to the path, or null when the path is not one that can be written.</summary>
    internal static IPropertyMapConfiguration Create(LambdaExpression destination, LambdaExpression source)
    {
        if (destination == null || !destination.IsMemberPath(out _))
        {
            return null;
        }
        var path = new MemberPath(destination.GetMembersChain());
        if (path.Length == 1)
        {
            var member = new MemberConfigurationExpression<TSource, TDestination, object>(path.Last, typeof(TSource));
            member.MapFromExpression(source);
            return member;
        }
        var reversed = new PathConfigurationExpression<TSource, TDestination, object>(destination, path);
        reversed.MapFromUntyped(source);
        return reversed;
    }
}
