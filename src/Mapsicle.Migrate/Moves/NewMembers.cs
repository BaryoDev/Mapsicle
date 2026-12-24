using Mapsicle.Migrate.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>Finds uses of names that only the charged versions of a library have.</summary>
internal static class NewMembers
{
    public static IEnumerable<string> Find(MoveContext context, Project project, IReadOnlyCollection<string> names, Func<SimpleNameSyntax, bool> belongs)
    {
        foreach (var file in context.Sources.Mentioning([project], [.. names]))
        {
            foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>())
            {
                if (names.Contains(name.Identifier.ValueText) && belongs(name))
                    yield return $"{name.Identifier.ValueText} at {context.Sources.Where(file, name)}";
            }
        }
    }
}
