using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// Rewrites package references. Which projects may move is decided before this runs; this only
/// changes text, and it never leaves two references to one package under the same condition.
/// </summary>
internal sealed class ReferenceMove(Workspace workspace, PackageMap map, MigrationReport report)
{
    private readonly HashSet<string> _freedProperties = new(StringComparer.OrdinalIgnoreCase);

    public void Apply(IReadOnlySet<Project> moving, IReadOnlySet<Project> staying)
    {
        var files = moving.SelectMany(p => p.Files).Distinct().ToList();
        foreach (var file in files)
            MoveReferences(file, InheritedBy(file, moving));
        foreach (var file in workspace.Files)
            MoveCentralVersions(file, moving, staying);
        RemoveFreedProperties();
    }

    /// <summary>The packages a project file already receives from a props or targets file, whatever the condition.</summary>
    private HashSet<string> InheritedBy(MsBuildFile file, IReadOnlySet<Project> moving)
    {
        var owner = moving.FirstOrDefault(p => p.File == file);
        if (owner is null)
            return [];
        return owner.Files.Where(f => f != file)
            .SelectMany(f => f.PackageItems())
            .Where(i => i.Kind != PackageItemKind.CentralVersion && i.Operation == "include" && i.Condition.Length == 0)
            .SelectMany(i => i.Ids)
            .Select(id => map.Ids.Contains(id) ? map[id]?.Id : id)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private void MoveReferences(MsBuildFile file, HashSet<string> inherited)
    {
        var items = file.PackageItems().Where(i => i.Kind != PackageItemKind.CentralVersion).ToList();
        MoveItems(file, items, inherited);
    }

    private void MoveItems(MsBuildFile file, List<PackageItem> items, HashSet<string> inherited)
    {
        var affected = items.Where(Replaced).ToList();
        // What is already in the file counts first, so a second run and a half-moved file both end
        // with one reference.
        var present = items.Where(i => !affected.Contains(i))
            .SelectMany(i => i.Ids.Select(id => (Id: id.ToLowerInvariant(), i.Operation, i.Condition)))
            .ToHashSet();
        // An unconditional item covers every conditional one, wherever it stands in the file.
        foreach (var item in affected.OrderBy(i => i.Condition.Length == 0 ? 0 : 1))
        {
            var kept = new List<string>();
            foreach (var id in item.Ids)
            {
                if (!map.Ids.Contains(id))
                {
                    kept.Add(id);
                    continue;
                }
                if (map[id] is not { } replacement)
                    continue;
                var target = replacement.Id.ToLowerInvariant();
                var covered = present.Contains((target, item.Operation, item.Condition))
                    || present.Contains((target, item.Operation, ""))
                    || (item.Operation == "include" && inherited.Contains(target));
                if (!covered)
                {
                    present.Add((target, item.Operation, item.Condition));
                    kept.Add(replacement.Id);
                }
            }
            if (kept.Count == 0)
                Remove(item);
            else
                Rewrite(item, kept);
        }
    }

    /// <summary>
    /// Whether this item names an old package on a version that moves. One file can hold a free
    /// version and a charged one under two conditions, and only the second is rewritten.
    /// </summary>
    private bool Replaced(PackageItem item)
    {
        if (!item.Names(map.Ids))
            return false;
        if ((item.RawVersionOverride ?? item.RawVersion) is not { } raw)
            return true;
        var versions = workspace.Properties.Expand(raw).Select(PackageVersionNumber.Lowest).ToList();
        return versions.Count == 0 || versions.Any(map.Applies);
    }

    private void Remove(PackageItem item)
    {
        FreeProperties(item);
        item.File.Edits.RemoveLines(item.File.Text, item.Element.Start, item.Element.End);
        var targets = string.Join(" and ", item.Ids.Where(map.Ids.Contains).Select(id => map[id]?.Id).OfType<string>().Distinct());
        Moved(item, targets.Length == 0 ? $"{Describe(item)} is removed, nothing uses it" : $"{Describe(item)} is removed, already covered by {targets}");
    }

    private void Rewrite(PackageItem item, List<string> ids)
    {
        var from = Describe(item);
        var value = string.Join(";", ids);
        var id = item.IdAttribute!;
        if (id.Value != value)
            item.File.Edits.Replace(id.ValueStart, id.ValueEnd, value);

        var version = map[item.Ids.First(map.Ids.Contains)]!.Version;
        var bare = item.RawVersion is null && item.RawVersionOverride is null;
        if (id.Value == value && bare)
            return;
        FreeProperties(item);
        SetMetadata(item, "Version", version);
        SetMetadata(item, "VersionOverride", version);
        var addVersion = bare && NeedsVersion(item);
        if (addVersion)
            item.File.Edits.Insert(id.End, $" Version=\"{version}\"");
        var shown = bare && !addVersion ? value : $"{value} {version}";
        Moved(item, $"{from} becomes {shown}");
    }

    /// <summary>
    /// A reference without a version, in a codebase without central versions, took the version another
    /// project asked for. The new package needs one written down.
    /// </summary>
    private bool NeedsVersion(PackageItem item)
        => item.Kind == PackageItemKind.Reference && item.Operation == "include"
            && workspace.Projects.Where(p => p.Files.Contains(item.File)).ToList() is { Count: > 0 } readers
            && readers.All(p => !PackageUse.IsCentrallyManaged(p) && item.Ids.Where(map.Ids.Contains).All(id => PackageUse.Versions(workspace, p, item, id).Count == 0));

    private static void SetMetadata(PackageItem item, string name, string value)
    {
        if (item.Element.Attribute(name) is { } attribute)
        {
            if (attribute.Value != value)
                item.File.Edits.Replace(attribute.ValueStart, attribute.ValueEnd, value);
        }
        else if (item.Element.Child(name) is { SelfClosing: false } child && child.InnerText(item.File.Text) != value)
        {
            item.File.Edits.Replace(child.OpenEnd, child.CloseStart, value);
        }
    }

    private void MoveCentralVersions(MsBuildFile file, IReadOnlySet<Project> moving, IReadOnlySet<Project> staying)
    {
        var items = file.PackageItems().Where(i => i.Kind == PackageItemKind.CentralVersion).ToList();
        var affected = items.Where(Replaced).ToList();
        if (affected.Count == 0)
            return;
        if (!moving.Any(p => p.Files.Contains(file)))
        {
            foreach (var item in affected)
                report.Add(map.Library, FindingKind.LeftAlone, Where(item), $"{Describe(item)} is a central version no moved project uses");
            return;
        }
        // With the same id on both sides there is no second entry to add, one version serves everyone.
        if (map.KeepsIds || !staying.Any(p => p.Files.Contains(file)))
        {
            MoveItems(file, items, []);
            return;
        }

        // A project that could not move still needs the old version, so the new one goes beside it.
        foreach (var group in affected.GroupBy(i => (Target: map[i.Ids.First(map.Ids.Contains)], i.Condition)))
        {
            if (group.Key.Target is not { } target || items.Any(i => i.Ids.Contains(target.Id, StringComparer.OrdinalIgnoreCase)))
                continue;
            var item = group.Last();
            var text = file.Text;
            var lineStart = text.LastIndexOf('\n', Math.Max(item.Element.Start - 1, 0)) + 1;
            var indent = text[lineStart..item.Element.Start];
            var separator = indent.Trim().Length == 0 ? file.File.NewLine + indent : "";
            file.Edits.Insert(item.Element.End, $"{separator}<{item.Element.Name} {item.IdAttribute!.Name}=\"{target.Id}\" Version=\"{target.Version}\" />");
            Moved(item, $"{target.Id} {target.Version} is added beside {Describe(item)}, which a project that was not moved still uses");
        }
    }

    private void FreeProperties(PackageItem item)
    {
        foreach (var name in PropertyTable.PropertiesUsed(item.RawVersion).Concat(PropertyTable.PropertiesUsed(item.RawVersionOverride)))
            _freedProperties.Add(name);
    }

    /// <summary>A version property is removed once nothing reads it, so no stale number is left behind.</summary>
    private void RemoveFreedProperties()
    {
        foreach (var name in _freedProperties)
        {
            var stillUsed = workspace.Files.Any(f => PropertyTable.PropertiesUsed(f.Edits.Apply(f.Text)).Contains(name, StringComparer.OrdinalIgnoreCase));
            var definitions = workspace.Properties.Definitions(name);
            if (stillUsed || definitions.Count == 0)
                continue;
            foreach (var definition in definitions)
            {
                var file = definition.File;
                file.Edits.RemoveLines(file.Text, definition.Element.Start, definition.Element.End);
                report.Add(map.Library, FindingKind.Moved, $"{workspace.Relative(file.Path)}:{Line(file, definition.Element)}",
                    $"property {definition.Element.Name} is removed, nothing reads it any more");
            }
        }
    }

    private void Moved(PackageItem item, string what) => report.Add(map.Library, FindingKind.Moved, Where(item), what);

    public string Where(PackageItem item) => $"{workspace.Relative(item.File.Path)}:{Line(item.File, item.Element)}";

    private static int Line(MsBuildFile file, XmlElementSpan element) => file.Text.AsSpan(0, element.Start).Count('\n') + 1;

    private static string Describe(PackageItem item)
    {
        var version = item.RawVersionOverride ?? item.RawVersion;
        return version is null ? string.Join(";", item.Ids) : $"{string.Join(";", item.Ids)} {version}";
    }
}
