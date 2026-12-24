namespace AutoMapper.Configuration;

/// <summary>What was configured for one destination member.</summary>
public class MemberConfigurationExpression<TSource, TDestination, TMember>(MemberInfo destinationMember, Type sourceType)
    : IMemberConfigurationExpression<TSource, TDestination, TMember>, IPropertyMapConfiguration
{
    private readonly Type _sourceType = sourceType;
    private MemberInfo[] _sourcePath;

    protected List<Action<PropertyMap>> PropertyMapActions { get; } = [];
    public MemberInfo DestinationMember { get; } = destinationMember;
    public LambdaExpression SourceExpression { get; private set; }
    public bool Ignored { get; private set; }

    public void MapAtRuntime() => PropertyMapActions.Add(member => member.Inline = false);
    public void NullSubstitute(object nullSubstitute) => PropertyMapActions.Add(member => member.NullSubstitute = nullSubstitute);
    public void ExplicitExpansion(bool value = true) => PropertyMapActions.Add(member => member.ExplicitExpansion = value);
    public void AllowNull() => PropertyMapActions.Add(member => member.AllowNull = true);
    public void DoNotAllowNull() => PropertyMapActions.Add(member => member.AllowNull = false);
    public void UseDestinationValue() => PropertyMapActions.Add(member => member.UseDestinationValue = true);
    public void DoNotUseDestinationValue() => PropertyMapActions.Add(member => member.UseDestinationValue = false);
    public void SetMappingOrder(int mappingOrder) => PropertyMapActions.Add(member => member.MappingOrder = mappingOrder);
    public void AddTransform(Expression<Func<TMember, TMember>> transformer) =>
        PropertyMapActions.Add(member => member.AddValueTransformation(new(member.DestinationType, transformer)));

    public void Ignore() => Ignore(ignorePaths: true);

    public void Ignore(bool ignorePaths)
    {
        Ignored = true;
        PropertyMapActions.Add(member =>
        {
            member.Ignored = true;
            if (ignorePaths)
            {
                member.TypeMap.IgnorePaths(DestinationMember);
            }
        });
    }

    public void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> mapExpression) => MapFromExpression(mapExpression);

    internal void MapFromExpression(LambdaExpression sourceExpression)
    {
        SourceExpression = sourceExpression;
        PropertyMapActions.Add(member => member.MapFrom(sourceExpression));
    }

    public void MapFrom(string sourceMembersPath)
    {
        _sourcePath = ReflectionHelper.GetMemberPath(_sourceType, sourceMembersPath);
        PropertyMapActions.Add(member => member.MapFrom(sourceMembersPath, _sourcePath));
    }

    public void MapFrom<TResult>(Func<TSource, TDestination, TResult> mappingFunction) =>
        MapFromFunction((source, destination, member, context) => mappingFunction(source, destination));

    public void MapFrom<TResult>(Func<TSource, TDestination, TMember, TResult> mappingFunction) =>
        MapFromFunction((source, destination, member, context) => mappingFunction(source, destination, member));

    public void MapFrom<TResult>(Func<TSource, TDestination, TMember, ResolutionContext, TResult> mappingFunction) =>
        MapFromFunction((source, destination, member, context) => mappingFunction(source, destination, member, context));

    private void MapFromFunction<TResult>(Expression<Func<TSource, TDestination, TMember, ResolutionContext, TResult>> function) => SetResolver(new FuncResolver(function));

    public void MapFrom<TValueResolver>() where TValueResolver : IValueResolver<TSource, TDestination, TMember> =>
        SetResolver(new ClassValueResolver(typeof(TValueResolver), typeof(IValueResolver<TSource, TDestination, TMember>)));

    public void MapFrom(IValueResolver<TSource, TDestination, TMember> valueResolver) =>
        SetResolver(new ClassValueResolver(valueResolver, typeof(IValueResolver<TSource, TDestination, TMember>)));

    public void MapFrom<TValueResolver, TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember)
        where TValueResolver : IMemberValueResolver<TSource, TDestination, TSourceMember, TMember> =>
        SetResolver(new ClassValueResolver(typeof(TValueResolver), typeof(IMemberValueResolver<TSource, TDestination, TSourceMember, TMember>)) { SourceMemberLambda = sourceMember });

    public void MapFrom<TValueResolver, TSourceMember>(string sourceMemberName)
        where TValueResolver : IMemberValueResolver<TSource, TDestination, TSourceMember, TMember> =>
        SetResolver(new ClassValueResolver(typeof(TValueResolver), typeof(IMemberValueResolver<TSource, TDestination, TSourceMember, TMember>), sourceMemberName));

    public void MapFrom<TSourceMember>(IMemberValueResolver<TSource, TDestination, TSourceMember, TMember> valueResolver, Expression<Func<TSource, TSourceMember>> sourceMember) =>
        SetResolver(new ClassValueResolver(valueResolver, typeof(IMemberValueResolver<TSource, TDestination, TSourceMember, TMember>)) { SourceMemberLambda = sourceMember });

    public void ConvertUsing<TValueConverter, TSourceMember>() where TValueConverter : IValueConverter<TSourceMember, TMember> =>
        SetResolver(ConverterClass<TValueConverter, TSourceMember>(null, null));

    public void ConvertUsing<TValueConverter, TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember) where TValueConverter : IValueConverter<TSourceMember, TMember> =>
        SetResolver(ConverterClass<TValueConverter, TSourceMember>(sourceMember, null));

    public void ConvertUsing<TValueConverter, TSourceMember>(string sourceMemberName) where TValueConverter : IValueConverter<TSourceMember, TMember> =>
        SetResolver(ConverterClass<TValueConverter, TSourceMember>(null, sourceMemberName));

    public void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter) => SetResolver(ConverterInstance(valueConverter, null, null));

    public void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter, Expression<Func<TSource, TSourceMember>> sourceMember) =>
        SetResolver(ConverterInstance(valueConverter, sourceMember, null));

    public void ConvertUsing<TSourceMember>(IValueConverter<TSourceMember, TMember> valueConverter, string sourceMemberName) =>
        SetResolver(ConverterInstance(valueConverter, null, sourceMemberName));

    private static ValueConverter ConverterClass<TValueConverter, TSourceMember>(LambdaExpression sourceMember, string sourceMemberName) =>
        new(typeof(TValueConverter), typeof(IValueConverter<TSourceMember, TMember>), sourceMemberName) { SourceMemberLambda = sourceMember };

    private static ValueConverter ConverterInstance<TSourceMember>(IValueConverter<TSourceMember, TMember> converter, LambdaExpression sourceMember, string sourceMemberName) =>
        new(converter, typeof(IValueConverter<TSourceMember, TMember>), sourceMemberName) { SourceMemberLambda = sourceMember };

    protected void SetResolver(IValueResolver resolver) => PropertyMapActions.Add(member => member.SetResolver(resolver));

    public void Condition(Func<TSource, TDestination, TMember, TMember, ResolutionContext, bool> condition) =>
        SetCondition((source, destination, value, member, context) => condition(source, destination, value, member, context));

    public void Condition(Func<TSource, TDestination, TMember, TMember, bool> condition) =>
        SetCondition((source, destination, value, member, context) => condition(source, destination, value, member));

    public void Condition(Func<TSource, TDestination, TMember, bool> condition) =>
        SetCondition((source, destination, value, member, context) => condition(source, destination, value));

    public void Condition(Func<TSource, TDestination, bool> condition) => SetCondition((source, destination, value, member, context) => condition(source, destination));
    public void Condition(Func<TSource, bool> condition) => SetCondition((source, destination, value, member, context) => condition(source));

    private void SetCondition(Expression<Func<TSource, TDestination, TMember, TMember, ResolutionContext, bool>> condition) =>
        PropertyMapActions.Add(member => member.Condition = condition);

    public void PreCondition(Func<TSource, bool> condition) => SetPreCondition((source, destination, context) => condition(source));
    public void PreCondition(Func<ResolutionContext, bool> condition) => SetPreCondition((source, destination, context) => condition(context));
    public void PreCondition(Func<TSource, ResolutionContext, bool> condition) => SetPreCondition((source, destination, context) => condition(source, context));
    public void PreCondition(Func<TSource, TDestination, ResolutionContext, bool> condition) => SetPreCondition((source, destination, context) => condition(source, destination, context));

    private void SetPreCondition(Expression<Func<TSource, TDestination, ResolutionContext, bool>> condition) =>
        PropertyMapActions.Add(member => member.PreCondition = condition);

    public void Configure(TypeMap typeMap)
    {
        var member = DestinationMember;
        if (member.DeclaringType.ContainsGenericParameters)
        {
            // Configured on the open type, applied to a closed one: same member, different MemberInfo.
            member = Array.Find(typeMap.DestinationTypeDetails.ReadAccessors, candidate => candidate.MetadataToken == DestinationMember.MetadataToken);
        }
        var propertyMap = typeMap.FindOrCreatePropertyMapFor(member, typeof(TMember) == typeof(object) ? member.GetMemberType() : typeof(TMember));
        foreach (var action in PropertyMapActions)
        {
            action(propertyMap);
        }
    }

    public LambdaExpression GetDestinationExpression() => new[] { DestinationMember }.ToLambda();

    public IPropertyMapConfiguration Reverse()
    {
        var destinationType = DestinationMember.DeclaringType;
        if (_sourcePath != null)
        {
            if (_sourcePath.Length > 1)
            {
                return null;
            }
            var reversed = new MemberConfigurationExpression<TDestination, TSource, object>(_sourcePath[0], destinationType);
            reversed.MapFrom(DestinationMember.Name);
            return reversed;
        }
        return destinationType.IsGenericTypeDefinition
            ? null
            : PathConfigurationExpression<TDestination, TSource, object>.Create(SourceExpression, GetDestinationExpression());
    }
}

/// <summary>What was configured for one destination member of a map between types known at run time.</summary>
public sealed class MemberConfigurationExpression(MemberInfo destinationMember, Type sourceType)
    : MemberConfigurationExpression<object, object, object>(destinationMember, sourceType), IMemberConfigurationExpression
{
    public void MapFrom(Type valueResolverType) =>
        SetResolver(new ClassValueResolver(valueResolverType, valueResolverType.GetGenericInterface(typeof(IValueResolver<,,>))));

    public void MapFrom(Type valueResolverType, string sourceMemberName) =>
        SetResolver(new ClassValueResolver(valueResolverType, valueResolverType.GetGenericInterface(typeof(IMemberValueResolver<,,,>)), sourceMemberName));

    public void MapFrom<TSource, TDestination, TSourceMember, TDestMember>(IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember> resolver, string sourceMemberName) =>
        SetResolver(new ClassValueResolver(resolver, typeof(IMemberValueResolver<TSource, TDestination, TSourceMember, TDestMember>), sourceMemberName));

    public void ConvertUsing(Type valueConverterType) => ConvertUsing(valueConverterType, null);

    public void ConvertUsing(Type valueConverterType, string sourceMemberName) =>
        SetResolver(new ValueConverter(valueConverterType, valueConverterType.GetGenericInterface(typeof(IValueConverter<,>)), sourceMemberName));

    public void ConvertUsing<TSourceMember, TDestinationMember>(IValueConverter<TSourceMember, TDestinationMember> valueConverter, string sourceMemberName) =>
        SetResolver(new ValueConverter(valueConverter, typeof(IValueConverter<TSourceMember, TDestinationMember>), sourceMemberName));
}
