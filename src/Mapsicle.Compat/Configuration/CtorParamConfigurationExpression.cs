namespace AutoMapper.Configuration;

/// <summary>What ForCtorParam configured for one constructor parameter.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CtorParamConfigurationExpression<TSource, TDestination>(string ctorParamName, Type sourceType)
    : ICtorParamConfigurationExpression<TSource>, ICtorParameterConfiguration
{
    private readonly List<Action<ConstructorParameterMap>> _actions = [];

    public string CtorParamName { get; } = ctorParamName;
    public Type SourceType { get; } = sourceType;

    public void MapFrom<TMember>(Expression<Func<TSource, TMember>> sourceMember) => _actions.Add(parameter => parameter.MapFrom(sourceMember));

    public void MapFrom<TMember>(Func<TSource, ResolutionContext, TMember> resolver)
    {
        Expression<Func<TSource, TDestination, TMember, ResolutionContext, TMember>> function = (source, destination, member, context) => resolver(source, context);
        _actions.Add(parameter => parameter.SetResolver(new FuncResolver(function)));
    }

    public void MapFrom(string sourceMembersPath)
    {
        var sourceMembers = ReflectionHelper.GetMemberPath(SourceType, sourceMembersPath);
        _actions.Add(parameter => parameter.MapFrom(sourceMembersPath, sourceMembers));
    }

    public void ExplicitExpansion(bool value = true) => _actions.Add(parameter => parameter.ExplicitExpansion = value);

    public void Configure(TypeMap typeMap)
    {
        var destination = typeMap.DestinationType;
        if (typeMap.ConstructorMap is not { } constructorMap)
        {
            throw new AutoMapperConfigurationException($"The type {destination.Name} does not have a constructor.\n{destination.FullName}");
        }
        if (constructorMap[CtorParamName] is not { } parameter)
        {
            throw new AutoMapperConfigurationException(
                $"{destination.Name} does not have a matching constructor with a parameter named '{CtorParamName}'.\n{destination.FullName}.{typeMap.CheckRecord()}");
        }
        foreach (var action in _actions)
        {
            action(parameter);
        }
    }
}
