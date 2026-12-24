using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Projects;

/// <summary>One project, props or targets file: its text, its elements and the edits planned for it.</summary>
internal sealed class MsBuildFile
{
    private MsBuildFile(TextFile file, XmlElementSpan? root, string? error)
    {
        File = file;
        Root = root;
        Error = error;
    }

    public TextFile File { get; }
    public XmlElementSpan? Root { get; }
    public string? Error { get; }
    public EditList Edits { get; } = new();
    public string Path => File.Path;
    public string Text => File.OriginalText;
    public string Directory => System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>Whether the older central versions SDK reads its versions here, as Update items.</summary>
    public bool HoldsOlderCentralVersions { get; set; }

    public bool IsProject => Path.EndsWith("proj", StringComparison.OrdinalIgnoreCase);

    public static MsBuildFile Load(string path)
    {
        var file = TextFile.Load(path);
        try
        {
            return new MsBuildFile(file, XmlTree.Parse(file.OriginalText), null);
        }
        catch (XmlSyntaxException error)
        {
            return new MsBuildFile(file, null, error.Message);
        }
    }

    public IEnumerable<XmlElementSpan> Elements(string name)
        => Root is null
            ? []
            : Root.DescendantsAndSelf().Where(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<PackageItem> PackageItems()
    {
        if (Root is null)
            yield break;
        foreach (var element in Root.DescendantsAndSelf())
        {
            if (PackageItem.KindOf(element.Name) is not { } kind)
                continue;
            var item = new PackageItem(this, element, kind);
            yield return HoldsOlderCentralVersions && kind == PackageItemKind.Reference && item.Operation == "update"
                ? item with { Kind = PackageItemKind.CentralVersion }
                : item;
        }
    }
}

internal enum PackageItemKind
{
    Reference,
    CentralVersion,
    GlobalReference,
}

/// <summary>A PackageReference, PackageVersion or GlobalPackageReference item.</summary>
internal sealed record PackageItem(MsBuildFile File, XmlElementSpan Element, PackageItemKind Kind)
{
    public static PackageItemKind? KindOf(string name) => name.ToLowerInvariant() switch
    {
        "packagereference" => PackageItemKind.Reference,
        "packageversion" => PackageItemKind.CentralVersion,
        "globalpackagereference" => PackageItemKind.GlobalReference,
        _ => null,
    };

    /// <summary>The attribute that names the package: Include, Update or Remove.</summary>
    public XmlAttributeSpan? IdAttribute
        => Element.Attribute("Include") ?? Element.Attribute("Update") ?? Element.Attribute("Remove");

    public string Operation => IdAttribute?.Name.ToLowerInvariant() ?? "";

    public IReadOnlyList<string> Ids
        => IdAttribute?.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    public string? RawVersion => Metadata("Version");
    public string? RawVersionOverride => Metadata("VersionOverride");

    public string Condition
    {
        get
        {
            var parts = new List<string>();
            for (var e = Element; e is not null; e = e.Parent)
            {
                if (e.Attribute("Condition") is { } condition && condition.Value.Trim().Length > 0)
                    parts.Add(condition.Value.Trim());
            }
            return string.Join(" and ", parts);
        }
    }

    public bool Names(IReadOnlySet<string> ids) => Ids.Any(ids.Contains);

    private string? Metadata(string name)
        => Element.Attribute(name)?.Value.Trim() ?? Element.Child(name)?.InnerText(File.Text);
}
