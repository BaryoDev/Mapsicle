namespace Mapsicle.Migrate.Projects;

/// <summary>What a target framework has without any package. A name missing here may still be in the framework, so only its presence is certain.</summary>
internal sealed class FrameworkSurface(PackageGraph packages)
{
    private static readonly string Runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
    private static readonly Lazy<PackageSurface> Standard21 = new(() => Of([Path.Combine(Runtime, "netstandard.dll")]));
    private static readonly Lazy<PackageSurface> Running = new(() => Of(Directory.EnumerateFiles(Runtime, "*.dll").Where(f => Path.GetFileName(f).StartsWith("System.", StringComparison.Ordinal))));

    /// <summary>Packages that became a part of .NET itself with version 10.</summary>
    private static readonly HashSet<string> InSince10 = new(StringComparer.OrdinalIgnoreCase)
        { "System.IO.Pipelines", "System.Linq.AsyncEnumerable", "System.Net.ServerSentEvents", "System.Threading.AccessControl" };

    /// <summary>
    /// Whether .NET itself holds what a package would add. Every System package that became part of it
    /// kept its name for the assembly, and stays below the version of the .NET that has all of it.
    /// </summary>
    public static bool Holds(string framework, string id, string version)
        => TargetFrameworks.Modern(framework) is { Major: >= 3 } running
            && (PackageVersionNumber.Lowest(version)?.Major ?? 0) <= Math.Max(running.Major, 4)
            && (running.Major >= 10 || !InSince10.Contains(id))
            && (id.StartsWith("System.", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
            && File.Exists(Path.Combine(Runtime, id + ".dll"));

    public async Task<IReadOnlyList<PackageSurface>> OfAsync(string framework)
    {
        var modern = TargetFrameworks.Modern(framework);
        if (modern is { Major: >= 5 } && modern.Major >= Environment.Version.Major)
            return [Standard21.Value, Running.Value];
        if (modern is { Major: >= 3 } || framework.StartsWith("netstandard2.1", StringComparison.OrdinalIgnoreCase))
            return [Standard21.Value];
        // .NET Framework 4.6.1 and later and .NET Core 2 have everything .NET Standard 2.0 has.
        return await packages.StandardAsync() is { } standard ? [standard] : [];
    }

    private static PackageSurface Of(IEnumerable<string> files)
    {
        var surface = new PackageSurface();
        foreach (var file in files)
        {
            using var stream = File.OpenRead(file);
            surface.Read(stream);
        }
        return surface;
    }
}
