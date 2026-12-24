namespace AutoMapper.Configuration.Conventions;

/// <summary>An extra way to find the source member for a destination name.</summary>
public interface ISourceToDestinationNameMapper
{
    MemberInfo GetSourceMember(TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string nameToSearch);

    /// <summary>Adds the settings of the same rule in the global configuration.</summary>
    void Merge(ISourceToDestinationNameMapper other);
}

/// <summary>Finds the source member, or the path of them, for a destination name.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class MemberConfiguration
{
    private NameSplitMember _nameSplitMember;

    public INamingConvention SourceNamingConvention { get; set; }
    public INamingConvention DestinationNamingConvention { get; set; }
    public List<ISourceToDestinationNameMapper> NameToMemberMappers { get; } = [];

    /// <summary>Appends the path found to <paramref name="resolvers"/> and returns true, or leaves it as it was.</summary>
    public bool IsMatch(ProfileMap options, TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string nameToSearch, List<MemberInfo> resolvers, bool isReverseMap)
    {
        if (GetSourceMember(sourceTypeDetails, destType, destMemberType, nameToSearch) is { } member)
        {
            resolvers.Add(member);
            return true;
        }
        return nameToSearch.Length == 0 || _nameSplitMember.IsMatch(options, sourceTypeDetails, destType, destMemberType, nameToSearch, resolvers, isReverseMap);
    }

    /// <summary>The single source member for the whole name, or null.</summary>
    public MemberInfo GetSourceMember(TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string nameToSearch)
    {
        var member = sourceTypeDetails.GetMember(nameToSearch);
        for (var index = 0; member == null && index < NameToMemberMappers.Count; index++)
        {
            member = NameToMemberMappers[index].GetSourceMember(sourceTypeDetails, destType, destMemberType, nameToSearch);
        }
        return member;
    }

    public void Seal()
    {
        var isDefault = SourceNamingConvention == PascalCaseNamingConvention.Instance && DestinationNamingConvention == PascalCaseNamingConvention.Instance;
        _nameSplitMember = isDefault ? new DefaultNameSplitMember() : new ConventionsNameSplitMember();
        _nameSplitMember.Parent = this;
    }

    /// <summary>Adds the global rules after this profile's own. Rules of the same type at the same place are combined.</summary>
    public void Merge(MemberConfiguration other)
    {
        var ownCount = NameToMemberMappers.Count;
        for (var index = 0; index < other.NameToMemberMappers.Count; index++)
        {
            var otherMapper = other.NameToMemberMappers[index];
            if (index < ownCount && NameToMemberMappers[index].GetType() == otherMapper.GetType())
            {
                NameToMemberMappers[index].Merge(otherMapper);
            }
            else
            {
                NameToMemberMappers.Add(otherMapper);
            }
        }
        SourceNamingConvention ??= other.SourceNamingConvention;
        DestinationNamingConvention ??= other.DestinationNamingConvention;
    }
}

/// <summary>Looks past recognised prefixes and postfixes of the destination name.</summary>
public sealed class PrePostfixName : ISourceToDestinationNameMapper
{
    public List<string> DestinationPrefixes { get; } = [];
    public List<string> DestinationPostfixes { get; } = [];

    public MemberInfo GetSourceMember(TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string nameToSearch) =>
        TypeDetails.PossibleNames(nameToSearch, DestinationPrefixes, DestinationPostfixes)
            .Select(sourceTypeDetails.GetMember)
            .FirstOrDefault(member => member != null);

    public void Merge(ISourceToDestinationNameMapper other)
    {
        var typedOther = (PrePostfixName)other;
        DestinationPrefixes.AddMissing(typedOther.DestinationPrefixes);
        DestinationPostfixes.AddMissing(typedOther.DestinationPostfixes);
    }
}

/// <summary>Compares names after replacing parts of them.</summary>
public sealed class ReplaceName : ISourceToDestinationNameMapper
{
    public List<MemberNameReplacer> MemberNameReplacers { get; } = [];

    public MemberInfo GetSourceMember(TypeDetails sourceTypeDetails, Type destType, Type destMemberType, string nameToSearch)
    {
        if (MemberNameReplacers.Count == 0)
        {
            return null;
        }
        var candidates = Array.ConvertAll(sourceTypeDetails.ReadAccessors, member => (Member: member, Names: PossibleNames(member.Name)));
        foreach (var name in PossibleNames(nameToSearch))
        {
            foreach (var candidate in candidates)
            {
                if (candidate.Names.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    return candidate.Member;
                }
            }
        }
        return null;
    }

    public void Merge(ISourceToDestinationNameMapper other) => MemberNameReplacers.AddMissing(((ReplaceName)other).MemberNameReplacers);

    // Each replacement alone, then all of them, then the name as it is.
    private List<string> PossibleNames(string name) =>
    [
        .. MemberNameReplacers.Select(replacer => replacer.Apply(name)),
        MemberNameReplacers.Aggregate(name, (current, replacer) => replacer.Apply(current)),
        name,
    ];
}

[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct MemberNameReplacer(string OriginalValue, string NewValue)
{
    internal string Apply(string name) => name.Replace(OriginalValue, NewValue);
}

/// <summary>Splits a destination name to find a path such as Customer.Name for CustomerName.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class NameSplitMember
{
    public MemberConfiguration Parent { get; set; }

    public abstract bool IsMatch(ProfileMap options, TypeDetails sourceType, Type destType, Type destMemberType, string nameToSearch, List<MemberInfo> resolvers, bool isReverseMap);

    /// <summary>Tries one split: a member for the first part, and a match for the rest inside that member's type.</summary>
    private protected bool TrySplit(ProfileMap options, TypeDetails sourceType, Type destType, Type destMemberType, string first, string rest,
        List<MemberInfo> resolvers, bool isReverseMap, out bool firstFound)
    {
        var member = Parent.GetSourceMember(sourceType, destType, destMemberType, first);
        firstFound = member != null;
        if (!firstFound)
        {
            return false;
        }
        resolvers.Add(member);
        if (Parent.IsMatch(options, options.CreateTypeDetails(member.GetMemberType()), destType, destMemberType, rest, resolvers, isReverseMap))
        {
            return true;
        }
        resolvers.RemoveAt(resolvers.Count - 1);
        return false;
    }
}

/// <summary>Splits at each upper case letter without allocating the list of words.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DefaultNameSplitMember : NameSplitMember
{
    public override bool IsMatch(ProfileMap options, TypeDetails sourceType, Type destType, Type destMemberType, string nameToSearch, List<MemberInfo> resolvers, bool isReverseMap)
    {
        var firstFound = false;
        for (var index = 1; index < nameToSearch.Length; index++)
        {
            if (char.IsUpper(nameToSearch[index]) && Try(index, out firstFound))
            {
                return true;
            }
        }
        // The last split found its first part, so the whole name is worth one more try with nothing left over.
        return firstFound && Try(nameToSearch.Length, out _);

        bool Try(int index, out bool found) => TrySplit(options, sourceType, destType, destMemberType,
            nameToSearch.Substring(0, index), nameToSearch.Substring(index), resolvers, isReverseMap, out found);
    }
}

/// <summary>Splits with the configured naming conventions.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ConventionsNameSplitMember : NameSplitMember
{
    public override bool IsMatch(ProfileMap options, TypeDetails sourceType, Type destType, Type destMemberType, string nameToSearch, List<MemberInfo> resolvers, bool isReverseMap)
    {
        var (from, to) = isReverseMap
            ? (Parent.SourceNamingConvention, Parent.DestinationNamingConvention)
            : (Parent.DestinationNamingConvention, Parent.SourceNamingConvention);
        var words = from.Split(nameToSearch);
        if (words.Length < 2)
        {
            return false;
        }
        for (var count = 1; count <= words.Length; count++)
        {
            var first = string.Join(to.SeparatorCharacter, words, 0, count);
            var rest = string.Join(to.SeparatorCharacter, words, count, words.Length - count);
            if (TrySplit(options, sourceType, destType, destMemberType, first, rest, resolvers, isReverseMap, out _))
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>Names the destination member a source member is mapped to, next to its own name.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public class MapToAttribute(string matchingName) : Attribute
{
    public string MatchingName { get; } = matchingName;
}
