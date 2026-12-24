using System.Text.RegularExpressions;
using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// EPPlus from version 5 on. Its free alternative, ClosedXML, has another object model and stores
/// some values another way, so no rewrite can be shown to keep a workbook the same. A reference that
/// no code uses is removed, and every other one is refused with each place that uses it.
/// docs/moving-off-paid-libraries.md has the reasons.
/// </summary>
internal sealed partial class EpplusMove : ILibraryMove
{
    public const string Package = "EPPlus";
    private const string Namespace = "OfficeOpenXml";
    private static readonly HashSet<string> Ids = new(StringComparer.OrdinalIgnoreCase) { Package, "EPPlus.Interfaces", "EPPlus.System.Drawing" };

    /// <summary>File types that hold code but are not parsed here. Finding the namespace in one is enough to refuse.</summary>
    private static readonly string[] OtherCode = [".cshtml", ".razor", ".vb", ".fs", ".csx", ".tt", ".aspx", ".ascx"];

    public string Name => "epplus";

    public async Task PlanAsync(MoveContext context)
    {
        var workspace = context.Workspace;
        var report = context.Report;
        var removable = new HashSet<Project>();
        var staying = new HashSet<Project>();
        foreach (var project in PackageUse.Direct(workspace, Ids))
        {
            var versions = PackageUse.References(project, Ids)
                .SelectMany(i => i.Ids.Where(Ids.Contains).SelectMany(id => PackageUse.Versions(workspace, project, i, id))).Distinct().ToList();
            var lowest = versions.Select(PackageVersionNumber.Lowest).OfType<Version>().Order().FirstOrDefault();
            if (!workspace.Selected.Contains(project))
            {
                staying.Add(project);
                continue;
            }
            if (lowest is { Major: < 5 })
            {
                staying.Add(project);
                report.Add(Package, FindingKind.LeftAlone, project.Name, $"{Package} {string.Join(", ", versions)}: this version is LGPL and free, so it does not have to move. It has had no release since January 2020.");
                continue;
            }
            if (PackageUse.LegacyReference(project, Ids) is { } legacy)
            {
                staying.Add(project);
                report.Add(Package, FindingKind.Refused, project.Name, legacy);
                continue;
            }

            var sites = workspace.Projects.Where(p => p.Closure().Contains(project)).SelectMany(p => Uses(context, p)).Distinct().ToList();
            if (sites.Count == 0)
            {
                removable.Add(project);
                continue;
            }
            staying.Add(project);
            report.Add(Package, FindingKind.Refused, project.Name,
                $"{Package} {string.Join(", ", versions)} was not replaced. ClosedXML is the free choice, and it has to be written by hand, because its cells store dates, text and formulas in other ways. {sites.Count} line{(sites.Count == 1 ? "" : "s")} to change: {string.Join("; ", sites)}");
        }

        var map = new PackageMap(Package, Ids.Select(id => new KeyValuePair<string, PackageTarget?>(id, null)));
        if (removable.Count > 0)
            new ReferenceMove(workspace, map, report).Apply(removable, staying);
        var foreign = await ForeignPackages.FindAsync(context, Ids, IsCharged, id => id.Contains(Package, StringComparison.OrdinalIgnoreCase), new HashSet<string>());
        await Leftovers.PlanAsync(context, new WatchedLibrary(Package, Ids, IsCharged), foreign, removable);
    }

    private static bool IsCharged(string id, Version? version) => version is { Major: >= 5 };

    private static IEnumerable<string> Uses(MoveContext context, Project project)
    {
        foreach (var file in project.Files)
        {
            foreach (var import in file.Elements("Using").Where(u => u.Attribute("Include")?.Value.StartsWith(Namespace, StringComparison.Ordinal) == true))
                yield return $"{context.Workspace.Relative(file.Path)}: a global using of {Namespace}";
        }
        foreach (var path in context.Workspace.OtherFiles.Where(f => OtherCode.Contains(Path.GetExtension(f).ToLowerInvariant())))
        {
            if (path.StartsWith(project.File.Directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.ReadAllText(path).Contains(Namespace, StringComparison.Ordinal))
                yield return $"{context.Workspace.Relative(path)}: names {Namespace}";
        }
        foreach (var file in context.Sources.Mentioning([project], Namespace, "ExcelPackage", "ExcelWorksheet", "ExcelRange"))
        {
            var lines = file.Text.Split('\n');
            var numbers = file.Root.DescendantNodes()
                .Where(n => n is UsingDirectiveSyntax u && (u.Name?.ToString() ?? "").StartsWith(Namespace, StringComparison.Ordinal)
                    || n is SimpleNameSyntax name && BelongsToEpplus().IsMatch(name.Identifier.ValueText))
                .Select(file.Line).Distinct();
            foreach (var number in numbers)
                yield return $"{context.Workspace.Relative(file.Path)}:{number} `{lines[number - 1].Trim()}`";
        }
    }

    [GeneratedRegex("^(OfficeOpenXml|Excel[A-Z]\\w*|EPPlusLicense|LicenseContext|Worksheets?|Cells|GetAsByteArray|SaveAs|SaveAsAsync|LoadFrom(Collection|DataTable|Arrays|Text|DataReader|Dictionaries)|Numberformat|AutoFitColumns|Dimension|PatternType|BackgroundColor|ConditionalFormatting|DataValidations|PivotTables|Drawings|Merge)$")]
    private static partial Regex BelongsToEpplus();
}
