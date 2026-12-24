using System.Text.RegularExpressions;
using Mapsicle.Migrate.Text;

namespace Mapsicle.Migrate.Projects;

internal sealed record PropertyDefinition(MsBuildFile File, XmlElementSpan Element, string Value);

/// <summary>
/// The properties written in the workspace's MSBuild files, read as text. MSBuild itself is never
/// asked, because evaluating a project runs whatever code its files call.
/// </summary>
internal sealed partial class PropertyTable
{
    private readonly Dictionary<string, List<PropertyDefinition>> _definitions = new(StringComparer.OrdinalIgnoreCase);

    public PropertyTable(IEnumerable<MsBuildFile> files)
    {
        foreach (var file in files)
        {
            foreach (var group in file.Elements("PropertyGroup"))
            {
                foreach (var property in group.Children)
                {
                    if (!_definitions.TryGetValue(property.Name, out var list))
                        _definitions[property.Name] = list = [];
                    list.Add(new PropertyDefinition(file, property, property.InnerText(file.Text)));
                }
            }
        }
    }

    public IReadOnlyList<PropertyDefinition> Definitions(string name)
        => _definitions.TryGetValue(name, out var list) ? list : [];

    /// <summary>Every value the text can stand for, one per definition of the properties in it.</summary>
    public IReadOnlyList<string> Expand(string text, int depth = 0)
    {
        var match = PropertyUse().Match(text);
        if (!match.Success)
            return [text];
        if (depth > 8)
            return [];
        return Definitions(match.Groups[1].Value)
            .Select(d => d.Value)
            .Distinct()
            .SelectMany(value => Expand(text[..match.Index] + value + text[(match.Index + match.Length)..], depth + 1))
            .Distinct()
            .Take(64)
            .ToList();
    }

    public static IEnumerable<string> PropertiesUsed(string? text)
        => text is null ? [] : PropertyUse().Matches(text).Select(m => m.Groups[1].Value);

    [GeneratedRegex(@"\$\(\s*([A-Za-z_][\w.-]*)\s*\)")]
    private static partial Regex PropertyUse();
}
