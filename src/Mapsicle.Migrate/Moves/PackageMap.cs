namespace Mapsicle.Migrate.Moves;

internal sealed record PackageTarget(string Id, string Version);

/// <summary>
/// Which package ids are replaced, from which versions, and by what. Two ids may lead to one package,
/// and an id without a target is removed.
/// </summary>
internal sealed class PackageMap
{
    private readonly Dictionary<string, PackageTarget?> _targets;
    private readonly Func<Version, bool> _applies;

    public PackageMap(string library, IEnumerable<KeyValuePair<string, PackageTarget?>> targets, Func<Version, bool>? applies = null)
    {
        Library = library;
        _targets = new Dictionary<string, PackageTarget?>(targets, StringComparer.OrdinalIgnoreCase);
        _applies = applies ?? (_ => true);
        Ids = _targets.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public string Library { get; }
    public IReadOnlySet<string> Ids { get; }

    /// <summary>True when only the version changes, so an old and a new reference are the same package.</summary>
    public bool KeepsIds => _targets.All(t => t.Key.Equals(t.Value?.Id, StringComparison.OrdinalIgnoreCase));

    public PackageTarget? this[string id] => _targets[id];

    /// <summary>Whether a reference to this version is replaced. An unknown version is, because its project was chosen to move.</summary>
    public bool Applies(Version? version) => version is null || _applies(version);
}
