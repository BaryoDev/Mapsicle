using Mapsicle.Migrate.Projects;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Moves;

/// <summary>Taking one call or assignment out of C# without touching anything around it.</summary>
internal static class SourceEdit
{
    /// <summary>
    /// Whether the expression can go and leave code that means the same: it is a statement of its own
    /// in a block, or the whole body of a lambda.
    /// </summary>
    public static bool CanRemove(ExpressionSyntax expression) => expression.Parent switch
    {
        ExpressionStatementSyntax { Parent: BlockSyntax or GlobalStatementSyntax or SwitchSectionSyntax } => true,
        LambdaExpressionSyntax lambda => lambda.ExpressionBody == expression,
        _ => false,
    };

    public static void Remove(SourceFile file, ExpressionSyntax expression)
    {
        if (expression.Parent is LambdaExpressionSyntax)
            file.Edits.Replace(expression.SpanStart, expression.Span.End, "{ }");
        else
            file.Edits.RemoveLines(file.Text, expression.Parent!.SpanStart, expression.Parent.Span.End);
    }

    /// <summary>Assignments to a member of this name, such as cfg.LicenseKey = "...".</summary>
    public static IEnumerable<AssignmentExpressionSyntax> AssignmentsTo(SourceFile file, string member)
        => file.Root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Where(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression))
            .Where(a => a.Left switch
            {
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == member,
                // The object initializer form, new X { LicenseKey = "..." }.
                IdentifierNameSyntax name => name.Identifier.ValueText == member && a.Parent is InitializerExpressionSyntax,
                _ => false,
            });

    /// <summary>The names of the calls and constructors this node is inside of, nearest first.</summary>
    public static IEnumerable<string> EnclosingCalls(SyntaxNode node)
        => node.Ancestors().Select(CalledName).OfType<string>();

    public static string? CalledName(SyntaxNode node) => node switch
    {
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name.Identifier.ValueText,
        InvocationExpressionSyntax { Expression: SimpleNameSyntax name } => name.Identifier.ValueText,
        InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } => binding.Name.Identifier.ValueText,
        ObjectCreationExpressionSyntax { Type: SimpleNameSyntax type } => type.Identifier.ValueText,
        ObjectCreationExpressionSyntax { Type: QualifiedNameSyntax type } => type.Right.Identifier.ValueText,
        _ => null,
    };
}
