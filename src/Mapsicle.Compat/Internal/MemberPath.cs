namespace AutoMapper.Internal;

/// <summary>A dotted path of members, such as <c>Customer.Address.City</c>.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly record struct MemberPath(MemberInfo[] Members)
{
    public static readonly MemberPath Empty = new([]);

    public MemberInfo First => Members[0];
    public MemberInfo Last => Members[Members.Length - 1];
    public int Length => Members.Length;

    public bool Equals(MemberPath other) => Members.SequenceEqual(other.Members);
    public override int GetHashCode() => Compatibility.Hash(Members);
    public override string ToString() => string.Join(".", Members.Select(member => member.Name));

    public bool StartsWith(MemberPath path)
    {
        if (path.Length > Length)
        {
            return false;
        }
        for (var index = 0; index < path.Length; index++)
        {
            if (Members[index] != path.Members[index])
            {
                return false;
            }
        }
        return true;
    }

    public MemberPath Concat(IEnumerable<MemberInfo> members) => new([.. Members, .. members]);
}
