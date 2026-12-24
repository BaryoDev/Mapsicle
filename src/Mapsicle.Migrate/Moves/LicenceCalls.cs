using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// The statements that hand a licence key to a library. The free versions have no such member, and
/// the statement does nothing else, so it is taken out.
/// </summary>
internal sealed class LicenceCalls(string library, string[] mentions, Func<SourceFile, IEnumerable<ExpressionSyntax>> find)
{
    public IEnumerable<string> Blockers(MoveContext context, Project project)
    {
        var sites = Sites(context, [project]).Where(s => !SourceEdit.CanRemove(s.Expression))
            .Select(s => context.Sources.Where(s.File, s.Expression)).ToList();
        if (sites.Count > 0)
            yield return $"a licence is set inside a larger expression, and taking it out could change what the rest does. Remove it by hand first: {string.Join("; ", sites)}";
    }

    public void Remove(MoveContext context, IReadOnlySet<Project> moving)
    {
        foreach (var (file, expression) in Sites(context, moving).ToList())
        {
            SourceEdit.Remove(file, expression);
            // The text itself is left out of the report, since it may be the key.
            context.Report.Add(library, FindingKind.Moved, context.Sources.Where(file, expression), "the statement that sets the licence is removed");
        }
    }

    private IEnumerable<(SourceFile File, ExpressionSyntax Expression)> Sites(MoveContext context, IEnumerable<Project> projects)
        => context.Sources.Mentioning(projects, mentions).SelectMany(f => find(f).Select(e => (f, e)));
}
