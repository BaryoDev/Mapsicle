using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mapsicle.Playground;

/// <summary>What the worker script calls. Each method answers with JSON and never throws.</summary>
public static partial class Exports
{
    [JSExport]
    internal static async Task<string> Run(string code)
        => JsonSerializer.Serialize(await SnippetRunner.RunAsync(code), Json.Default.RunResult);

    [JSExport]
    internal static void WarmUp() => SnippetRunner.WarmUp();

    [JSExport]
    internal static string Deep(int levels, string shape)
        => JsonSerializer.Serialize(DeepChain.Map(levels, shape), Json.Default.DeepResult);

    [JSExport]
    internal static async Task<string> Migrate(string files)
#if MIGRATE
        => JsonSerializer.Serialize(await MoverRun.RunAsync(files), Json.Default.MigrateResult);
#else
        => await Task.FromResult(JsonSerializer.Serialize(
            new MigrateResult(false, null, "", [], "", null, "", "This playground was built without src/Mapsicle.Migrate."), Json.Default.MigrateResult));
#endif
}

internal static partial class Page
{
    /// <summary>Output so far, sent while the snippet runs, so that it is not lost when the snippet has to be killed.</summary>
    [JSImport("output", "page")]
    internal static partial void Output(string text);

    /// <summary>Compiling is over and the snippet starts, which is when its time limit starts too.</summary>
    [JSImport("started", "page")]
    internal static partial void Started();
}

internal sealed record RunResult(bool Ok, string Output, IReadOnlyList<SnippetDiagnostic> Diagnostics, string? Error, double Milliseconds, double CompileMilliseconds);

internal sealed record SnippetDiagnostic(string Id, string Severity, string Message, int Line, int Column, int EndLine, int EndColumn);

internal sealed record DeepResult(bool Ok, string Shape, int LevelsIn, int? LevelsOut, string? ExceptionType, string? Error, double Milliseconds);

/// <param name="Files">Only the files that changed, whole, by the path they were given under.</param>
/// <param name="Findings">As the command's own JSON report has them: library, kind, where and what.</param>
internal sealed record MigrateResult(bool Ok, int? ExitCode, string Outcome, Dictionary<string, string> Files, string Diff, JsonElement? Findings, string Report, string? Error);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RunResult))]
[JsonSerializable(typeof(DeepResult))]
[JsonSerializable(typeof(MigrateResult))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class Json : JsonSerializerContext;
