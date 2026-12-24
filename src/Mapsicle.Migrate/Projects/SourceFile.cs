using Mapsicle.Migrate.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Mapsicle.Migrate.Projects;

/// <summary>A C# file, parsed once and edited by position so that its formatting is kept.</summary>
internal sealed class SourceFile
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Preview, DocumentationMode.None);
    private SyntaxNode? _root;

    private SourceFile(TextFile file) => File = file;

    public TextFile File { get; }
    public EditList Edits { get; } = new();
    public string Path => File.Path;
    public string Text => File.OriginalText;
    public SyntaxNode Root => _root ??= CSharpSyntaxTree.ParseText(Text, Options).GetRoot();

    public static SourceFile Load(string path) => new(TextFile.Load(path));

    public int Line(SyntaxNode node) => Text.AsSpan(0, node.SpanStart).Count('\n') + 1;
}

/// <summary>The C# files of the workspace, each belonging to the nearest project above it.</summary>
internal sealed class SourceSet
{
    private readonly Workspace _workspace;
    private readonly Dictionary<string, SourceFile> _loaded = new(Workspace.PathComparer);
    private readonly ILookup<Project, string> _paths;

    public SourceSet(Workspace workspace)
    {
        _workspace = workspace;
        var byFolder = workspace.Projects.ToLookup(p => p.File.Directory, Workspace.PathComparer);
        _paths = workspace.OtherFiles
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => Owners(f).Select(p => (Project: p, Path: f)))
            .ToLookup(x => x.Project, x => x.Path);

        IEnumerable<Project> Owners(string path)
        {
            for (var folder = System.IO.Path.GetDirectoryName(path); folder is not null && folder.Length >= workspace.Root.Length; folder = System.IO.Path.GetDirectoryName(folder))
            {
                if (byFolder.Contains(folder))
                    return byFolder[folder];
            }
            return [];
        }
    }

    public IEnumerable<SourceFile> Changed => _loaded.Values.Where(f => !f.Edits.IsEmpty);

    public IEnumerable<string> PathsOf(Project project) => _paths[project];

    /// <summary>The files of the given projects whose text mentions one of the words.</summary>
    public IEnumerable<SourceFile> Mentioning(IEnumerable<Project> projects, params string[] words)
    {
        foreach (var path in projects.SelectMany(p => _paths[p]).Distinct())
        {
            if (!_loaded.TryGetValue(path, out var file))
                _loaded[path] = file = SourceFile.Load(path);
            if (words.Any(w => file.Text.Contains(w, StringComparison.Ordinal)))
                yield return file;
        }
    }

    public string Where(SourceFile file, SyntaxNode node) => $"{_workspace.Relative(file.Path)}:{file.Line(node)}";
}
