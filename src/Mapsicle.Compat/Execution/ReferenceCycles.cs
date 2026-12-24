namespace AutoMapper.Execution;

/// <summary>
/// Finds types that can contain themselves, before their plans are built, and makes their maps
/// remember what they have already mapped.
/// </summary>
internal static class ReferenceCycles
{
    /// <summary>How deep structs that contain themselves are followed. Copies of a struct have no identity to remember them by.</summary>
    private const int ValueTypeMaxDepth = 10;

    internal static void Mark(IGlobalConfiguration configuration, TypeMap typeMap) => Visit(configuration, typeMap, []);

    private static void Visit(IGlobalConfiguration configuration, TypeMap typeMap, HashSet<TypeMap> path)
    {
        path.Add(typeMap);
        foreach (var memberMap in MemberMapsIncludingDerived(configuration, typeMap))
        {
            var memberTypeMap = ResolveMemberTypeMap(configuration, memberMap);
            if (memberTypeMap == null || memberTypeMap.HasTypeConverter)
            {
                continue;
            }
            if (memberTypeMap.PreserveReferences || path.Count == configuration.MaxExecutionPlanDepth)
            {
                memberMap.Inline = false;
            }
            if (memberTypeMap.PreserveReferences || memberTypeMap.MapExpression != null)
            {
                continue;
            }
            if (path.Contains(memberTypeMap))
            {
                if (memberTypeMap.SourceType.IsValueType || memberTypeMap.DestinationType.IsValueType)
                {
                    if (memberTypeMap.MaxDepth == 0)
                    {
                        memberTypeMap.MaxDepth = ValueTypeMaxDepth;
                    }
                    continue;
                }
                memberMap.Inline = false;
                memberTypeMap.PreserveReferences = true;
                foreach (var derivedTypeMap in configuration.GetIncludedTypeMaps(memberTypeMap.IncludedDerivedTypes))
                {
                    derivedTypeMap.PreserveReferences = true;
                }
            }
            Visit(configuration, memberTypeMap, path);
        }
        path.Remove(typeMap);
    }

    private static IEnumerable<MemberMap> MemberMapsIncludingDerived(IGlobalConfiguration configuration, TypeMap typeMap) => typeMap.HasDerivedTypesToInclude
        ? typeMap.MemberMaps.Concat(configuration.GetIncludedTypeMaps(typeMap.IncludedDerivedTypes).SelectMany(derived => derived.MemberMaps))
        : typeMap.MemberMaps;

    private static TypeMap ResolveMemberTypeMap(IGlobalConfiguration configuration, MemberMap memberMap)
    {
        if (!memberMap.CanResolveValue)
        {
            return null;
        }
        var types = memberMap.Types();
        return types.ContainsGenericParameters ? null : configuration.ResolveAssociatedTypeMap(types);
    }
}
