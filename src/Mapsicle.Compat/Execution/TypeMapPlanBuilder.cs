using static System.Linq.Expressions.Expression;

namespace AutoMapper.Execution;

/// <summary>Builds the plan of one type map: create the destination, fill each member, run the actions.</summary>
internal sealed class TypeMapPlanBuilder(MapperConfiguration configuration, TypeMap typeMap)
{
    private readonly ParameterExpression _source = Parameter(typeMap.SourceType, "source");
    private readonly ParameterExpression _initialDestination = Parameter(typeMap.DestinationType, "destination");
    private readonly ParameterExpression _destination = Variable(typeMap.DestinationType, "typeMapDestination");

    // Which member is being mapped, as a place in the list below. One handler around the whole plan
    // reads it to name the member that failed, instead of a handler around every member.
    private readonly ParameterExpression _step = Variable(typeof(int), "step");
    private readonly List<MemberMap> _members = [];

    private Type DestinationType => typeMap.DestinationType;

    internal LambdaExpression Build()
    {
        if (typeMap.TypeConverter is { } converter)
        {
            ParameterExpression[] parameters = [_source, _initialDestination, ExpressionTools.Context];
            return Lambda(converter.GetExpression(configuration, parameters).To(DestinationType), parameters);
        }
        ReferenceCycles.Mark(configuration, typeMap);
        var create = CreateDestination();
        var map = WithinMaxDepth(Fill(create));
        map = LabelErrors(RecallOr(map));

        var variables = new List<ParameterExpression> { _destination, _step };
        var body = new List<Expression>();
        foreach (var includedMember in typeMap.IncludedMembersTypeMaps)
        {
            variables.Add(includedMember.Variable);
            body.Add(Assign(includedMember.Variable, includedMember.MemberExpression.Inline(_source).NullSafe()));
        }
        if (ContextCalls.EnsureOwnContext(typeMap) is { } ensureOwnContext)
        {
            body.Add(ensureOwnContext);
        }
        body.Add(map);
        var plan = Block(variables, body);
        return Lambda(typeof(Func<,,,>).MakeGenericType(typeMap.SourceType, DestinationType, typeof(ResolutionContext), DestinationType),
            ValueMapping.GuardNullSource(typeMap.Profile, _source, _initialDestination, plan, null), _source, _initialDestination, ExpressionTools.Context);
    }

    private Expression LabelErrors(Expression map)
    {
        if (_members.Count == 0)
        {
            return map;
        }
        var error = Parameter(typeof(Exception), "ex");
        return TryCatch(map, Catch(error,
            Throw(Call(MappingFailures.LabelMemberMethod, error, Constant(_members.ToArray()), _step), map.Type),
            Call(MappingFailures.ShouldLabelMethod, error, _step)));
    }

    private Expression BeginMember(MemberMap memberMap)
    {
        _members.Add(memberMap);
        return Assign(_step, Constant(_members.Count));
    }

    private void EndMembers(List<Expression> body)
    {
        if (_members.Count > 0)
        {
            body.Add(Assign(_step, Constant(0)));
        }
    }

    private Expression CreateDestination()
    {
        var created = NewDestination();
        var assign = Assign(_destination, DestinationType.IsValueType ? created : Coalesce(_initialDestination, created.To(DestinationType)));
        return typeMap.PreserveReferences ? Block(assign, ContextCalls.RememberDestination(_source, _destination)) : assign;
    }

    private Expression NewDestination()
    {
        if (typeMap.CustomCtorFunction is { } construct)
        {
            return construct.Inline(_source, ExpressionTools.Context);
        }
        if (typeMap.ConstructorMapping)
        {
            return CallConstructor(typeMap.ConstructorMap);
        }
        return DestinationType.IsInterface
            ? Throw(New(typeof(AutoMapperMappingException).GetConstructor([typeof(string), typeof(Exception), typeof(TypeMap)]),
                Constant("Cannot create interface " + DestinationType), Constant(null, typeof(Exception)), Constant(typeMap)), DestinationType)
            : ObjectFactory.GenerateConstructorExpression(DestinationType);
    }

    private Expression CallConstructor(ConstructorMap constructorMap)
    {
        var arguments = new List<ParameterExpression>();
        var body = new List<Expression>();
        foreach (var parameter in constructorMap.CtorParams)
        {
            var argument = Variable(parameter.DestinationType, parameter.DestinationName);
            arguments.Add(argument);
            body.Add(BeginMember(parameter));
            body.Add(Assign(argument, ConstructorArgument(parameter)));
        }
        EndMembers(body);
        // Mapping an argument can lead back to this object and finish it, so look again.
        body.Add(RecallOr(New(constructorMap.Ctor, arguments)));
        return Block(arguments, body);
    }

    private Expression ConstructorArgument(ConstructorParameterMap parameter)
    {
        var defaultValue = parameter.DefaultValue();
        var resolved = Resolve(parameter, SourceOf(parameter), defaultValue);
        var value = Variable(resolved.Type, "resolvedValue");
        return Block([value], Assign(value, resolved), MapValue(parameter, value, defaultValue));
    }

    private Expression Fill(Expression createDestination)
    {
        var body = new List<Expression> { createDestination };
        if (typeMap.MaxDepth > 0)
        {
            body.Add(ContextCalls.EnterDepth(typeMap));
        }
        body.AddRange(typeMap.BeforeMapActions.Select(RunAction));
        foreach (var propertyMap in typeMap.OrderedPropertyMaps().Where(propertyMap => propertyMap.CanResolveValue))
        {
            var begin = BeginMember(propertyMap);
            var assign = AssignMember(propertyMap, _destination, propertyMap.DestinationMember);
            // The constructor has set it already, unless it was given an existing object.
            body.Add(typeMap.ConstructorParameterMatches(propertyMap.DestinationName)
                ? _initialDestination.IfNull(Default(assign.Type), Block(begin, assign))
                : Block(begin, assign));
        }
        foreach (var pathMap in typeMap.PathMaps.Where(pathMap => !pathMap.Ignored))
        {
            body.Add(BeginMember(pathMap));
            body.Add(AssignPath(pathMap));
        }
        EndMembers(body);
        body.AddRange(typeMap.AfterMapActions.Select(RunAction));
        if (typeMap.MaxDepth > 0)
        {
            body.Add(ContextCalls.LeaveDepth(typeMap));
        }
        body.Add(_destination);
        return Block(body);

        Expression RunAction(LambdaExpression action) => action.Inline(_source, _destination, ExpressionTools.Context);
    }

    private Expression WithinMaxDepth(Expression map) =>
        ContextCalls.IsOverMaxDepth(typeMap) is { } isOver ? Condition(isOver, Default(DestinationType), map) : map;

    private Expression RecallOr(Expression map) => !typeMap.PreserveReferences ? map
        : DestinationType.IsValueType ? RecallValueOr(map)
        : Coalesce(ContextCalls.RecallDestination(_source, DestinationType).To(DestinationType), map);

    private Expression RecallValueOr(Expression map)
    {
        var recalled = Variable(typeof(object), "recalled");
        return Block([recalled],
            Assign(recalled, ContextCalls.RecallDestination(_source, DestinationType)),
            recalled.IfNull(map, recalled.To(DestinationType)));
    }

    /// <summary>Creates each missing object on the way to the member, then assigns it.</summary>
    private Expression AssignPath(PathMap pathMap)
    {
        var owner = ((MemberExpression)pathMap.DestinationExpression.InlineConverted(_destination)).Expression;
        var body = new List<Expression>();
        foreach (var (step, member, target) in owner.ReadChain())
        {
            var missing = member.CanBeSet()
                ? Assign(MakeMemberAccess(target, member), ObjectFactory.GenerateConstructorExpression(step.Type))
                : (Expression)Throw(New(typeof(NullReferenceException).GetConstructor([typeof(string)]),
                    Constant($"{step} cannot be null because it's used by ForPath.")), step.Type);
            body.Add(step.IfNull(missing, Default(step.Type)));
        }
        body.Add(AssignMember(pathMap, owner, pathMap.MemberPath.Last));
        return Block(body);
    }

    /// <summary>PreCondition, resolve, map, transform, Condition, assign, in that order.</summary>
    private Expression AssignMember(MemberMap memberMap, Expression owner, MemberInfo member)
    {
        var access = MakeMemberAccess(owner, member);
        var isReadOnly = !member.CanBeSet();
        var current = member is PropertyInfo { CanRead: false } ? Default(memberMap.DestinationType) : (Expression)access;
        var source = SourceOf(memberMap);

        var resolved = Resolve(memberMap, source, current);
        var resolvedValue = Variable(resolved.Type, "resolvedValue");
        var mapped = MapValue(memberMap, resolvedValue, ExistingValue(memberMap, current, isReadOnly));

        var variables = new List<ParameterExpression> { resolvedValue };
        var body = new List<Expression> { Assign(resolvedValue, resolved) };
        var value = resolvedValue;
        if (mapped != resolvedValue)
        {
            value = Variable(mapped.Type, "mappedValue");
            variables.Add(value);
            body.Add(Assign(value, mapped));
        }
        if (memberMap.Condition is { } condition)
        {
            var assign = isReadOnly ? (Expression)value : Assign(access, value);
            body.Add(IfThen(condition.InlineConverted(source, _destination, value, current, ExpressionTools.Context), assign));
        }
        else if (!isReadOnly)
        {
            body.Add(Assign(access, value));
        }
        var all = Block(typeof(void), variables, body);
        return memberMap.PreCondition is { } preCondition
            ? IfThen(preCondition.InlineConverted(source, _destination, ExpressionTools.Context), all)
            : all;
    }

    /// <summary>What to map onto: the current value when it must be kept, or when the caller passed in the whole destination.</summary>
    private Expression ExistingValue(MemberMap memberMap, Expression current, bool isReadOnly)
    {
        if (isReadOnly || memberMap.UseDestinationValue is true)
        {
            return current;
        }
        var none = Default(memberMap.DestinationType);
        return DestinationType.IsValueType ? none : Condition(ReferenceEqual(_initialDestination, ExpressionTools.Null), none, current);
    }

    private Expression MapValue(MemberMap memberMap, ParameterExpression value, Expression destination)
    {
        var types = memberMap.Types();
        var mapped = memberMap.Inline
            ? ValueMapping.Build(configuration, typeMap.Profile, types, value, memberMap, destination)
            : ValueMapping.GuardNullSource(typeMap.Profile, value, destination, ContextCalls.Map(types, value, destination, memberMap), memberMap);
        return memberMap.Transform(mapped);
    }

    private Expression Resolve(MemberMap memberMap, Expression source, Expression current)
    {
        var value = memberMap.Resolver?.GetExpression(configuration, memberMap, source, _destination, current) ?? current;
        if (memberMap.NullSubstitute != null)
        {
            return memberMap.SubstituteNull(value);
        }
        var sourceType = memberMap.SourceType;
        return !memberMap.AllowsNullDestinationValues && sourceType is { IsClass: true, IsAbstract: false, IsArray: false }
            ? Coalesce(value, ObjectFactory.GenerateConstructorExpression(sourceType).To(value.Type))
            : value;
    }

    private Expression SourceOf(MemberMap memberMap) => memberMap.IncludedMember?.Variable ?? _source;
}
