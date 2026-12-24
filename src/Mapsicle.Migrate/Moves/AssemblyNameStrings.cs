using System.Text.RegularExpressions;
using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>Code that names the AutoMapper assembly in a string. The compiler cannot catch these.</summary>
internal static partial class AssemblyNameStrings
{
    private static readonly HashSet<string> Loaders = ["Load", "LoadFrom", "LoadWithPartialName", "LoadFromAssemblyName", "AssemblyName"];

    public static void Rewrite(MoveContext context, IReadOnlySet<Project> projects)
    {
        foreach (var file in context.Sources.Mentioning(projects, "\"AutoMapper", ", AutoMapper"))
        {
            foreach (var literal in file.Root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                var value = literal.Token.ValueText;
                var where = context.Sources.Where(file, literal);
                // "AutoMapper.IMapper, AutoMapper" and the longer form with a version and a key.
                if (QualifiedName().Match(value) is { Success: true } qualified)
                    Replace(qualified.Groups["type"].Value + ", " + Destinations.DropInAssembly);
                else if (IsAssemblyName(value) && NamesAnAssembly(literal))
                    Replace(Destinations.DropInAssembly);
                else if (IsAssemblyName(value))
                    context.Report.Add("AutoMapper", FindingKind.Note, where, $"the string \"{value}\" was kept. If it is compared with an assembly name, that name is now {Destinations.DropInAssembly}.");

                void Replace(string text)
                {
                    file.Edits.Replace(literal.SpanStart, literal.Span.End, SymbolDisplay.FormatLiteral(text, quote: true));
                    context.Report.Add("AutoMapper", FindingKind.Moved, where, $"\"{value}\" becomes \"{text}\"");
                }
            }
        }
    }

    private static bool IsAssemblyName(string value) => value == "AutoMapper" || value.StartsWith("AutoMapper, Version=", StringComparison.Ordinal);

    private static bool NamesAnAssembly(LiteralExpressionSyntax literal)
        => literal.Parent is ArgumentSyntax { Parent.Parent: var call } && call switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => Loaders.Contains(member.Name.Identifier.ValueText),
            ObjectCreationExpressionSyntax created => created.Type.ToString().EndsWith("AssemblyName", StringComparison.Ordinal),
            _ => false,
        };

    [GeneratedRegex(@"^(?<type>AutoMapper\.[\w.+`]+)\s*,\s*AutoMapper(?:\s*,.*)?$")]
    private static partial Regex QualifiedName();
}
