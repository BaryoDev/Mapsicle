using System.Text.RegularExpressions;
using Mapsicle.Migrate.Projects;
using Mapsicle.Migrate.Reporting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>Code that names an assembly the drop-in replaces, or its file, in a string. The compiler cannot catch these.</summary>
internal static partial class AssemblyNameStrings
{
    private static readonly HashSet<string> Loaders = ["Load", "LoadFrom", "LoadWithPartialName", "LoadFromAssemblyName", "AssemblyName"];

    public static void Rewrite(MoveContext context, IReadOnlySet<Project> projects)
    {
        RewriteNames(context, projects);
        RewriteFileNames(context, projects);
    }

    private static void RewriteNames(MoveContext context, IReadOnlySet<Project> projects)
    {
        foreach (var file in context.Sources.Mentioning(projects, "\"AutoMapper", ", AutoMapper"))
        {
            foreach (var literal in file.Root.DescendantNodes().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression)))
            {
                var value = literal.Token.ValueText;
                var where = context.Sources.Where(file, literal);
                // "AutoMapper.IMapper, AutoMapper" and the longer form with a version and a key.
                if (QualifiedName().Match(value) is { Success: true } qualified && IsReplaced(qualified.Groups["assembly"].Value))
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

    /// <summary>
    /// A path to the assembly means the file in the build output, which has another name now. It can
    /// mean another file when the repository holds one by that name, so then it stays.
    /// </summary>
    private static void RewriteFileNames(MoveContext context, IReadOnlySet<Project> projects)
    {
        var checkedInFiles = context.CheckedInFiles.ToLookup(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        foreach (var file in context.Sources.Mentioning(projects, [.. AutoMapperMove.ContainedIds.Select(id => id + ".dll")]))
        {
            foreach (var node in file.Root.DescendantNodes())
            {
                var (token, isWhole) = node switch
                {
                    LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression) => (literal.Token, true),
                    // The end of $"{folder}/AutoMapper.dll".
                    InterpolatedStringExpressionSyntax { Contents: [.., InterpolatedStringTextSyntax last] } all => (last.TextToken, all.Contents.Count == 1),
                    _ => default,
                };
                if (FileNameAtTheEnd().Match(token.ValueText ?? "") is not { Success: true } path || !IsReplaced(path.Groups["assembly"].Value))
                    continue;
                var fileName = path.Groups["assembly"].Value + ".dll";
                var checkedIn = checkedInFiles[fileName].FirstOrDefault();
                var where = context.Sources.Where(file, node);
                var start = token.Text.LastIndexOf(fileName, StringComparison.OrdinalIgnoreCase);
                // Spaces make it as likely to be a sentence, and $"{name}AutoMapper.dll" can end another file's name.
                if (start < 0 || path.Value.Any(char.IsWhiteSpace) || !(isWhole || path.Groups["folder"].Success))
                {
                    context.Report.Add("AutoMapper", FindingKind.Note, where, $"{node} was kept. If it is the path of the assembly in the build output, that file is now {Destinations.DropInAssembly}.dll.");
                }
                else if (checkedIn is not null)
                {
                    context.Report.Add("AutoMapper", FindingKind.Note, where, $"{node} was kept, because the repository has {checkedIn}. If it means the assembly in the build output, that file is now {Destinations.DropInAssembly}.dll.");
                }
                else
                {
                    file.Edits.Replace(token.SpanStart + start, token.SpanStart + start + fileName.Length, Destinations.DropInAssembly + ".dll");
                    context.Report.Add("AutoMapper", FindingKind.Moved, where, $"{node} now names {Destinations.DropInAssembly}.dll");
                }
            }
        }
    }

    private static bool IsAssemblyName(string value) => IsReplaced(value.Split(", Version=")[0]);

    private static bool IsReplaced(string assembly) => AutoMapperMove.ContainedIds.Contains(assembly);

    private static bool NamesAnAssembly(LiteralExpressionSyntax literal)
        => literal.Parent is ArgumentSyntax { Parent.Parent: var call } && call switch
        {
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } => Loaders.Contains(member.Name.Identifier.ValueText),
            ObjectCreationExpressionSyntax created => created.Type.ToString().EndsWith("AssemblyName", StringComparison.Ordinal),
            _ => false,
        };

    [GeneratedRegex(@"^(?<type>AutoMapper\.[\w.+`]+)\s*,\s*(?<assembly>AutoMapper[\w.]*)(?:\s*,.*)?$")]
    private static partial Regex QualifiedName();

    [GeneratedRegex(@"^(?<folder>.*[\\/])?(?<assembly>AutoMapper[\w.]*)\.dll$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex FileNameAtTheEnd();
}
