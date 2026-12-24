using System.Reflection;

namespace Mapsicle.Migrate;

/// <summary>The packages this tool moves code to.</summary>
internal static class Destinations
{
    /// <summary>The drop-in's package id. It is written nowhere else, tests and messages included.</summary>
    public const string DropInPackage = "Mapsicle.Compat";

    /// <summary>The assembly the drop-in's types live in, for code that names an assembly in a string.</summary>
    public const string DropInAssembly = DropInPackage;

    /// <summary>
    /// The packages the drop-in brings with it, by the lowest version it asks for. Written down
    /// because it is needed before the drop-in is on a feed this machine can read.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> DropInDependencies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Mapsicle"] = "",
        ["Microsoft.Extensions.DependencyInjection.Abstractions"] = "6.0.0",
        ["Microsoft.Extensions.Options"] = "6.0.0",
        ["Microsoft.Extensions.Primitives"] = "6.0.0",
    };

    /// <summary>The drop-in and the tool are released together, so the tool's version is the default.</summary>
    public static string DefaultDropInVersion { get; } =
        typeof(Destinations).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
}
