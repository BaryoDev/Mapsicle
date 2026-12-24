using Mapsicle.Migrate.Projects;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// AutoMapper calls that were gone by version 9, so the drop-in does not have them. They are found so
/// that the project is refused with the list of places to change, instead of moved and left not compiling.
/// </summary>
internal static class RemovedApi
{
    /// <summary>Only the static class had these.</summary>
    private static readonly HashSet<string> StaticOnly = ["Initialize", "Reset"];

    /// <summary>An instance held in a member called Mapper has these too, so they count only when there is none.</summary>
    private static readonly HashSet<string> StaticOrInstance =
        ["Map", "AssertConfigurationIsValid", "Configuration", "Instance", "CreateMap"];

    /// <summary>Version 8 made a map for a pair nobody configured unless these said no. Version 9 stopped, and took them out.</summary>
    private static readonly HashSet<string> Settings = ["CreateMissingTypeMaps", "ValidateInlineMaps"];

    private static readonly HashSet<string> Methods = ["ResolveUsing", "ProjectUsing"];

    public static IEnumerable<string> Before9(MoveContext context, Project project)
    {
        var sites = new List<string>();
        var hasMember = context.Sources.Mentioning(project.Closure(), "Mapper").Any(DeclaresMapperMember);
        foreach (var file in context.Sources.Mentioning([project], "Mapper."))
        {
            foreach (var access in file.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                var name = access.Name.Identifier.ValueText;
                var isStatic = (StaticOnly.Contains(name) || (!hasMember && StaticOrInstance.Contains(name)))
                    && access.Expression.ToString() is "Mapper" or "AutoMapper.Mapper";
                if (isStatic || (Methods.Contains(name) && access.Parent is InvocationExpressionSyntax))
                    sites.Add($"{access.Expression.ToString().Split('\n')[0].Trim()}.{name} at {context.Sources.Where(file, access)}");
            }
        }
        sites.AddRange(NewMembers.Find(context, project, Settings, _ => true));
        if (sites.Count > 0)
            yield return $"it uses calls AutoMapper removed by version 9, which the drop-in does not have: {string.Join("; ", sites.Take(200))}{(sites.Count > 200 ? $"; and {sites.Count - 200} more" : "")}";
    }

    private static bool DeclaresMapperMember(SourceFile file)
        => file.Root.DescendantNodes().Any(n => n switch
        {
            PropertyDeclarationSyntax property => property.Identifier.ValueText == "Mapper",
            VariableDeclaratorSyntax variable => variable.Identifier.ValueText == "Mapper",
            ParameterSyntax parameter => parameter.Identifier.ValueText == "Mapper",
            _ => false,
        });
}
