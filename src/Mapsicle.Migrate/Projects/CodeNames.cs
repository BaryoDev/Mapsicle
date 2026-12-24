using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Mapsicle.Migrate.Projects;

/// <summary>
/// The names one project's code uses, to compare with what a package has. It works without a
/// compilation, so a name counts when the namespace it needs is within reach.
/// </summary>
internal sealed partial class CodeNames
{
    private sealed record CodeFile(SourceFile? Source, string Text, HashSet<string> Words, HashSet<string> Reached);

    private readonly List<CodeFile> _files = [];
    private readonly HashSet<string> _everywhere;
    private readonly HashSet<string> _imported = [];

    public CodeNames(SourceSet sources, Project project)
    {
        _everywhere = project.Files.SelectMany(f => f.Elements("Using")).Select(e => e.Attribute("Include")?.Value).OfType<string>().ToHashSet();
        foreach (var source in sources.Of(project))
            Add(source, source.Text);
        foreach (var text in sources.OtherCodeOf(project).Select(File.ReadAllText))
            Add(null, text);
        _imported.UnionWith(_everywhere);
    }

    private void Add(SourceFile? source, string text)
    {
        var reached = new HashSet<string>();
        // An import in a Razor file or a global using serves the files beside it as well.
        var imports = source is null
            ? Import().Matches(text).Select(m => (Name: m.Groups["name"].Value, Everywhere: true))
            : source.Root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>()
                .Select(u => (Name: u.NamespaceOrType.ToString().Replace("global::", ""), Everywhere: u.GlobalKeyword.RawKind != 0));
        foreach (var (name, everywhere) in imports)
        {
            (everywhere ? _everywhere : reached).Add(name);
            _imported.Add(name);
        }
        foreach (Match match in Namespace().Matches(text))
        {
            for (var name = match.Groups["name"].Value; name.Length > 0; name = name.Contains('.') ? name[..name.LastIndexOf('.')] : "")
                reached.Add(name);
        }
        _files.Add(new CodeFile(source, text, Word().Matches(text).Select(m => m.Value).ToHashSet(), reached));
    }

    /// <summary>The namespaces the code imports, which have to exist for it to compile.</summary>
    public IReadOnlySet<string> Imported => _imported;

    /// <summary>Whether the project has the namespace itself, or one below it.</summary>
    public bool Declares(string space) => _files.Any(f => f.Reached.Contains(space) && Namespace().Matches(f.Text).Any(m => (m.Groups["name"].Value + ".").StartsWith(space + ".", StringComparison.Ordinal)));

    public bool Uses(PackageSurface surface, Func<(string Namespace, string Name), bool> inFramework)
        => _files.Any(file =>
            surface.Types.Any(t => !inFramework(t) && (Names(file, t.Name) is { } type && InReach(file, t.Namespace, type)))
            || surface.Extensions.Any(e => file.Words.Contains(e.Name) && InReach(file, e.Namespace, e.Name)));

    private static string? Names(CodeFile file, string type)
    {
        if (file.Words.Contains(type))
            return type;
        // [Required] is RequiredAttribute.
        const string suffix = "Attribute";
        return type.EndsWith(suffix, StringComparison.Ordinal) && type.Length > suffix.Length && file.Words.Contains(type[..^suffix.Length]) ? type[..^suffix.Length] : null;
    }

    private bool InReach(CodeFile file, string space, string name)
    {
        var imported = space.Length == 0 || file.Reached.Contains(space) || _everywhere.Contains(space);
        if (file.Source is null)
            return imported || file.Text.Contains($"{space}.{name}", StringComparison.Ordinal);
        if (!imported && !file.Text.Contains($"{space}.{name}", StringComparison.Ordinal))
            return false;
        return file.Source.Root.DescendantNodes().OfType<SimpleNameSyntax>()
            .Any(n => n.Identifier.ValueText == name && (imported || Qualified(n).EndsWith($"{space}.{name}", StringComparison.Ordinal)));
    }

    /// <summary>The name with everything written before it, without type arguments.</summary>
    private static string Qualified(SimpleNameSyntax name) => name.Parent switch
    {
        QualifiedNameSyntax q when q.Right == name => $"{q.Left}.{name.Identifier.ValueText}",
        MemberAccessExpressionSyntax m when m.Name == name => $"{m.Expression}.{name.Identifier.ValueText}",
        _ => name.Identifier.ValueText,
    };

    [GeneratedRegex(@"\b(?:using|Imports|open)\s+(?:static\s+)?(?:\w+\s*=\s*)?(?:global::)?(?<name>\w+(?:\.\w+)*)")]
    private static partial Regex Import();

    [GeneratedRegex(@"\bnamespace\s+(?<name>\w+(?:\.\w+)*)", RegexOptions.IgnoreCase)]
    private static partial Regex Namespace();

    [GeneratedRegex(@"\w+")]
    private static partial Regex Word();
}
