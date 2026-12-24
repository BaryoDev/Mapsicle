using System.Globalization;
using System.Text.RegularExpressions;

namespace Mapsicle.Migrate.Projects;

/// <summary>Which dependency group of a package a project gets. Only the frameworks these libraries have shipped for.</summary>
internal static partial class TargetFrameworks
{
    public static IReadOnlyList<string> Of(Workspace workspace, Project project)
        => project.Files.SelectMany(f => new[] { "TargetFramework", "TargetFrameworks" }.SelectMany(f.Elements).Select(e => e.InnerText(f.Text)))
            .SelectMany(workspace.Properties.Expand)
            .SelectMany(v => v.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(v => Parse(v) is not null)
            .Distinct().ToList();

    /// <summary>The version of .NET Core or .NET 5 and later that a framework stands for, or null for the other families.</summary>
    public static Version? Modern(string framework) => Parse(framework) is { Kind: "netcoreapp" } parsed ? parsed.Version : null;

    /// <summary>
    /// The folder under lib or ref a project on this framework compiles against, or null when none
    /// fits. A folder for one platform only serves a project that names a platform too.
    /// </summary>
    public static string? NearestFolder(string framework, IEnumerable<string> folders)
    {
        var project = Parse(framework);
        return folders.Where(f => !f.Contains('-') || framework.Contains('-'))
            .Select(f => (Folder: f, Rank: f.Length == 0 ? (0, new Version(0, 0)) : Rank(project, Parse(f))))
            .Where(f => f.Rank is not null)
            .OrderByDescending(f => f.Rank!.Value.Kind).ThenByDescending(f => f.Rank!.Value.Version)
            .Select(f => f.Folder).FirstOrDefault();
    }

    /// <summary>The lines of the group closest to the framework, and those outside any group.</summary>
    public static IEnumerable<PackageDependency> Nearest(string framework, IReadOnlyList<PackageDependency> dependencies)
        => dependencies.GroupBy(d => d.IsFramework).SelectMany(g => NearestOf(framework, g.ToList()));

    private static IEnumerable<PackageDependency> NearestOf(string framework, IReadOnlyList<PackageDependency> dependencies)
    {
        var project = Parse(framework);
        var best = dependencies.Select(d => d.Framework).Where(f => f.Length > 0).Distinct()
            .Select(f => (Text: f, Rank: Rank(project, Parse(f))))
            .Where(f => f.Rank is not null)
            .OrderByDescending(f => f.Rank!.Value.Kind).ThenByDescending(f => f.Rank!.Value.Version)
            .Select(f => f.Text).FirstOrDefault();
        return dependencies.Where(d => d.Framework.Length == 0 || d.Framework == best);
    }

    private static (int Kind, Version Version)? Rank((string Kind, Version Version)? project, (string Kind, Version Version)? group)
    {
        if (project is not { } p || group is not { } g)
            return null;
        if (p.Kind == g.Kind)
            return g.Version <= p.Version ? (2, g.Version) : null;
        return g.Kind == "netstandard" && g.Version <= HighestStandard(p) ? (1, g.Version) : null;
    }

    /// <summary>The newest .NET Standard a framework implements, which .NET Framework stopped at 2.0.</summary>
    private static Version HighestStandard((string Kind, Version Version) framework) => framework.Kind switch
    {
        "netcoreapp" => framework.Version.Major >= 3 ? new(2, 1) : framework.Version.Major == 2 ? new(2, 0) : new(1, 6),
        _ => framework.Version >= new Version(4, 6, 1) ? new(2, 0) : new(1, 2),
    };

    private static (string Kind, Version Version)? Parse(string text)
    {
        if (Name().Match(text.Trim()) is not { Success: true } match)
            return null;
        var number = match.Groups["version"].Value;
        var kind = match.Groups["kind"].Value.TrimStart('.').ToLowerInvariant();
        // net48 and .NETFramework4.8 are one family, net8.0 and netcoreapp3.1 another.
        if (!number.Contains('.'))
            return kind == "net" ? ("netframework", Version.Parse(string.Join('.', number.Select(c => c.ToString(CultureInfo.InvariantCulture)).Append("0").Take(3)))) : null;
        return Version.TryParse(number, out var version) ? (kind is "net" ? "netcoreapp" : kind, version) : null;
    }

    [GeneratedRegex(@"^(?<kind>\.?NETFramework|\.?NETCoreApp|\.?NETStandard|net)(?<version>[\d.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Name();
}
