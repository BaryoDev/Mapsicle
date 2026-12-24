namespace Mapsicle.Migrate.Moves;

internal sealed record PackageTarget(string Id, string Version);

/// <summary>Which package ids are replaced, and by what. Two ids may lead to one package.</summary>
internal sealed class PackageMap
{
    private readonly Dictionary<string, PackageTarget> _targets;

    public PackageMap(string library, IEnumerable<KeyValuePair<string, PackageTarget>> targets)
    {
        Library = library;
        _targets = new Dictionary<string, PackageTarget>(targets, StringComparer.OrdinalIgnoreCase);
        Ids = _targets.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public string Library { get; }
    public IReadOnlySet<string> Ids { get; }
    public PackageTarget this[string id] => _targets[id];
}
