using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>
/// The two things AutoMapper's published upgrade guide for version 15 asks callers to add: a licence
/// key, and a logger factory as the second argument of MapperConfiguration. Version 14 has neither.
/// </summary>
internal static class AutoMapperPaidShape
{
    public static readonly LicenceCalls Licence = new("AutoMapper", ["LicenseKey"], file =>
        SourceEdit.AssignmentsTo(file, "LicenseKey")
            .Where(a => SourceEdit.EnclosingCalls(a).Any(c => c is "AddAutoMapper" or "MapperConfiguration" or "MapperConfigurationExpression")));

    public static void Rewrite(MoveContext context, IReadOnlySet<Project> projects)
    {
        Licence.Remove(context, projects);
        foreach (var file in context.Sources.Mentioning(projects, "MapperConfiguration"))
        {
            foreach (var created in file.Root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>().Where(IsConfiguration))
            {
                if (created.ArgumentList is not { Arguments: { Count: 2 } arguments })
                    continue;
                if (arguments[0].NameColon?.Name.Identifier.ValueText == "loggerFactory")
                    file.Edits.Replace(arguments[0].SpanStart, arguments[1].SpanStart, "");
                else
                    file.Edits.Replace(arguments[0].Span.End, arguments[1].Span.End, "");
                context.Report.Add("AutoMapper", FindingKind.Moved, context.Sources.Where(file, created), "the logger factory argument of MapperConfiguration is removed, as version 14 does not take one");
            }
        }
    }

    private static bool IsConfiguration(BaseObjectCreationExpressionSyntax created) => created switch
    {
        ImplicitObjectCreationExpressionSyntax => SourceEdit.TargetType(created) == "MapperConfiguration",
        _ => SourceEdit.CalledName(created) == "MapperConfiguration",
    };
}
