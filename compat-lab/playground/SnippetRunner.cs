using System.Diagnostics;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Mapsicle.Playground;

/// <summary>Compiles a snippet with top-level statements, runs it, and reports what it printed.</summary>
internal static class SnippetRunner
{
    // The usings that a new console project adds by itself. AutoMapper is not one of them, so a
    // snippet is as long here as it is in a project.
    private const string ProjectUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    private static readonly CSharpParseOptions s_language = new(LanguageVersion.Latest);
    private static readonly SyntaxTree s_usings = CSharpSyntaxTree.ParseText(ProjectUsings, s_language);
    private static readonly List<MetadataReference> s_references = LoadReferences();
    private static int s_runs;

    public static async Task<RunResult> RunAsync(string code)
    {
        var clock = Stopwatch.StartNew();
        var output = new SnippetOutput();
        double compiled = 0;
        IReadOnlyList<SnippetDiagnostic> diagnostics = [];
        var console = (Console.Out, Console.Error);
        try
        {
            var assembly = Compile(code, out diagnostics);
            compiled = clock.Elapsed.TotalMilliseconds;
            if (assembly is null)
                return Result(false, null);

            Console.SetOut(output);
            Console.SetError(output);
            Page.Started();
            clock.Restart();
            await StartAsync(assembly);
            return Result(true, null);
        }
        catch (Exception error)
        {
            return Result(false, ErrorText.Of(error));
        }
        finally
        {
            Console.SetOut(console.Out);
            Console.SetError(console.Error);
        }

        RunResult Result(bool ok, string? error)
            => new(ok, output.ToString(), diagnostics, error, compiled == 0 || diagnostics.Any(d => d.Severity == "error") ? 0 : clock.Elapsed.TotalMilliseconds, compiled);
    }

    /// <summary>Compiles a small program and throws it away, so that the compiler is loaded.</summary>
    public static void WarmUp()
        => Compile("using AutoMapper; Console.WriteLine(new MapperConfiguration(c => c.CreateMap<A, A>()).CreateMapper().Map<A>(new A())); class A { public int Id { get; set; } }", out _);

    private static Assembly? Compile(string code, out IReadOnlyList<SnippetDiagnostic> diagnostics)
    {
        var compilation = CSharpCompilation.Create(
            // A name of its own each time, since assemblies are never unloaded here.
            $"Snippet{++s_runs}",
            [CSharpSyntaxTree.ParseText(code, s_language, "snippet.cs"), s_usings],
            s_references,
            // One thread is all there is in the browser, and a parallel build would wait for a second one.
            new CSharpCompilationOptions(OutputKind.ConsoleApplication, optimizationLevel: OptimizationLevel.Release, concurrentBuild: false, allowUnsafe: true,
                // Off in every SDK project too: a package built for an earlier .NET runs on this one.
                specificDiagnosticOptions: [new("CS1701", ReportDiagnostic.Suppress), new("CS1702", ReportDiagnostic.Suppress)]));

        using var image = new MemoryStream();
        var emitted = compilation.Emit(image);
        diagnostics = emitted.Diagnostics
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .OrderByDescending(d => d.Severity)
            .ThenBy(d => d.Location.SourceSpan.Start)
            .Select(Describe)
            .ToList();
        return emitted.Success ? Assembly.Load(image.ToArray()) : null;
    }

    private static async Task StartAsync(Assembly assembly)
    {
        var entry = assembly.EntryPoint!;
        // For an async program the compiler adds an entry point that blocks on the real one, and
        // blocking is not possible on the only thread. The real one is beside it.
        var program = entry.DeclaringType!
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m != entry && m.Name is "<Main>$" or "Main" && typeof(Task).IsAssignableFrom(m.ReturnType)) ?? entry;

        object?[] arguments = program.GetParameters().Length == 0 ? [] : [Array.Empty<string>()];
        if (program.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null) is Task running)
            await running;
    }

    private static SnippetDiagnostic Describe(Diagnostic diagnostic)
    {
        var span = diagnostic.Location.GetLineSpan();
        return new SnippetDiagnostic(
            diagnostic.Id,
            diagnostic.Severity.ToString().ToLowerInvariant(),
            diagnostic.GetMessage(),
            span.StartLinePosition.Line + 1,
            span.StartLinePosition.Character + 1,
            span.EndLinePosition.Line + 1,
            span.EndLinePosition.Character + 1);
    }

    private static List<MetadataReference> LoadReferences()
    {
        var self = typeof(SnippetRunner).Assembly;
        return self.GetManifestResourceNames()
            .Where(name => name.StartsWith("reference/", StringComparison.Ordinal))
            .Select(MetadataReference (name) => MetadataReference.CreateFromStream(self.GetManifestResourceStream(name)!))
            .ToList();
    }
}
