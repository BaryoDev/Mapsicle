using System.Text.RegularExpressions;

namespace Mapsicle.Migrate.Projects;

/// <summary>The lowest version a NuGet version or range allows, enough to tell one major from another.</summary>
internal static partial class PackageVersionNumber
{
    public static Version? Lowest(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var match = Number().Match(text);
        if (!match.Success)
            return null;
        var parts = match.Value.Split('.').Select(int.Parse).ToArray();
        return new Version(parts[0], parts.Length > 1 ? parts[1] : 0, parts.Length > 2 ? parts[2] : 0);
    }

    [GeneratedRegex(@"\d{1,8}(\.\d{1,8}){0,2}")]
    private static partial Regex Number();
}
