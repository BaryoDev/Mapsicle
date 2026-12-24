using AutoMapper.Internal.Mappers;

namespace AutoMapper.Configuration;

/// <summary>What a custom validator is told about each map or built in mapper visited.</summary>
public readonly record struct ValidationContext(TypePair Types, MemberMap MemberMap, List<Exception> Exceptions, TypeMap TypeMap = null, IObjectMapper ObjectMapper = null);

/// <summary>Finds members with no source, and nested pairs nothing can map.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public class ConfigurationValidator(IGlobalConfiguration config)
{
    private readonly IGlobalConfigurationExpression _expression = ((MapperConfiguration)config).ConfigurationExpression;

    public void AssertConfigurationExpressionIsValid(TypeMap[] typeMaps)
    {
        if (!_expression.AllowAdditiveTypeMapCreation)
        {
            CheckForDuplicates();
        }
        AssertConfigurationIsValid(typeMaps);
    }

    public void AssertConfigurationIsValid(TypeMap[] typeMaps)
    {
        var errors = new List<Exception>();
        var incomplete =
            (from typeMap in typeMaps
             where typeMap.ShouldCheckForValid
             let unmapped = typeMap.GetUnmappedPropertyNames()
             let canConstruct = typeMap.PassesCtorValidation
             where unmapped.Length > 0 || !canConstruct
             select new AutoMapperConfigurationException.TypeMapConfigErrors(typeMap, unmapped, canConstruct)).ToArray();
        if (incomplete.Length > 0)
        {
            errors.Add(new AutoMapperConfigurationException(incomplete));
        }
        var visit = new Visit(config, _expression.Validators, errors);
        foreach (var typeMap in typeMaps)
        {
            visit.Map(typeMap.Types, typeMap, null);
        }
        if (errors.Count > 0)
        {
            throw errors.Count == 1 ? errors[0] : new AggregateException(errors);
        }
    }

    private void CheckForDuplicates()
    {
        var duplicates = _expression.Profiles.Append((IProfileConfiguration)_expression)
            .SelectMany(profile => profile.TypeMapConfigs, (profile, map) => (profile.ProfileName, map.Types))
            .GroupBy(map => map.Types, map => map.ProfileName)
            .Where(sameTypes => sameTypes.Count() > 1)
            .Select(sameTypes => new DuplicateTypeMapConfigurationException.TypeMapConfigErrors(sameTypes.Key, [.. sameTypes]))
            .ToArray();
        if (duplicates.Length > 0)
        {
            throw new DuplicateTypeMapConfigurationException(duplicates);
        }
    }

    // Walks nested maps with a list of its own rather than by recursion, so a long chain of types
    // cannot use up the stack.
    private sealed class Visit(IGlobalConfiguration config, List<Action<ValidationContext>> validators, List<Exception> errors)
    {
        private readonly HashSet<TypeMap> _checked = [];
        private readonly HashSet<TypePair> _collections = [];

        public void Map(TypePair types, TypeMap typeMap, MemberMap memberMap)
        {
            _collections.Clear();
            var pending = new Stack<(TypePair Types, TypeMap TypeMap, MemberMap MemberMap)>();
            pending.Push((types, typeMap, memberMap));
            while (pending.Count > 0)
            {
                var next = pending.Pop();
                foreach (var nested in Check(next.Types, next.TypeMap, next.MemberMap).Reverse())
                {
                    pending.Push(nested);
                }
            }
        }

        private IEnumerable<(TypePair, TypeMap, MemberMap)> Check(TypePair types, TypeMap typeMap, MemberMap memberMap)
        {
            if (typeMap == null)
            {
                if (types.ContainsGenericParameters)
                {
                    return [];
                }
                typeMap = config.ResolveTypeMap(types);
            }
            if (typeMap != null)
            {
                return _checked.Add(typeMap) && Passes(new(types, memberMap, errors, typeMap)) && typeMap.ShouldCheckForValid ? NestedPairs(typeMap) : [];
            }
            if (config.FindMapper(types) is not { } mapper)
            {
                errors.Add(new AutoMapperConfigurationException(memberMap.TypeMap.Types) { MemberMap = memberMap });
                return [];
            }
            return Passes(new(types, memberMap, errors, ObjectMapper: mapper)) && mapper.AssociatedTypes(types) is { } itemTypes && IsSmaller(itemTypes, types)
                ? [(itemTypes, null, memberMap)]
                : [];
        }

        // A collection of itself, such as class Tree : List<Tree>, has items of its own type. Any
        // longer loop of collection types comes back to a pair already walked for its items.
        private bool IsSmaller(TypePair itemTypes, TypePair types) => itemTypes != types && (!types.IsCollection() || !itemTypes.IsCollection() || _collections.Add(itemTypes));

        private static IEnumerable<(TypePair, TypeMap, MemberMap)> NestedPairs(TypeMap typeMap)
        {
            foreach (var memberMap in typeMap.MemberMaps)
            {
                if (memberMap.Ignored || (memberMap is PropertyMap && typeMap.ConstructorParameterMatches(memberMap.DestinationName)))
                {
                    continue;
                }
                // The type of the value is not known until a map runs.
                if (memberMap.SourceType.IsGenericParameter || memberMap.SourceType == typeof(object))
                {
                    continue;
                }
                yield return (new(memberMap.SourceType, memberMap.DestinationType), null, memberMap);
            }
        }

        private bool Passes(ValidationContext context)
        {
            try
            {
                foreach (var validator in validators)
                {
                    validator(context);
                }
                return true;
            }
            catch (Exception error)
            {
                errors.Add(error);
                return false;
            }
        }
    }
}
