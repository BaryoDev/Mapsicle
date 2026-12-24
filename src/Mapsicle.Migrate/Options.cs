namespace Mapsicle.Migrate;

internal sealed class UsageException(string message) : Exception(message);

/// <summary>The command line, parsed.</summary>
internal sealed class Options
{
    public static readonly string[] Libraries = ["automapper", "mediatr", "masstransit", "fluentassertions", "epplus"];

    public string Target { get; private set; } = "";
    public IReadOnlySet<string> Only { get; private set; } = Libraries.ToHashSet();
    public bool DryRun { get; private set; }
    public bool NoVerify { get; private set; }
    public bool AllowDirty { get; private set; }
    public bool All { get; private set; }
    public bool Offline { get; private set; }
    public bool RollbackOnFailure { get; private set; }
    public bool Help { get; private set; }
    public bool ShowVersion { get; private set; }
    public string? PackageVersion { get; private set; }
    public string? Source { get; private set; }
    public List<string> Reports { get; } = [];

    public static Options Parse(IReadOnlyList<string> args)
    {
        var options = new Options();
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? inline = null;
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.IndexOf('=') is > 0 and var at)
            {
                inline = arg[(at + 1)..];
                arg = arg[..at];
            }

            switch (arg)
            {
                case "--only":
                    options.Only = ReadLibraries(Value());
                    break;
                case "--package-version":
                    options.PackageVersion = Value();
                    break;
                case "--source":
                    var source = Value();
                    // The restore runs in other folders, so a relative folder would point elsewhere there.
                    options.Source = Directory.Exists(source) ? Path.GetFullPath(source) : source;
                    break;
                case "--report":
                    options.Reports.Add(Value());
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--no-verify":
                    options.NoVerify = true;
                    break;
                case "--allow-dirty":
                    options.AllowDirty = true;
                    break;
                case "--all":
                    options.All = true;
                    break;
                case "--offline":
                    options.Offline = true;
                    break;
                case "--rollback-on-failure":
                    options.RollbackOnFailure = true;
                    break;
                case "--help" or "-h" or "-?":
                    options.Help = true;
                    break;
                case "--version":
                    options.ShowVersion = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new UsageException($"Unknown option {arg}.");
                    if (options.Target.Length > 0)
                        throw new UsageException($"Only one path can be given, and there are two: {options.Target} and {arg}.");
                    options.Target = arg;
                    break;
            }

            string Value()
            {
                if (inline is not null)
                    return inline;
                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new UsageException($"{arg} needs a value.");
                return args[++i];
            }
        }

        if (options.Help || options.ShowVersion)
            return options;
        if (options.Target.Length == 0)
            throw new UsageException("Give the folder, solution or project to move.");
        if (!Directory.Exists(options.Target) && !File.Exists(options.Target))
            throw new UsageException($"{options.Target} does not exist.");
        if (File.Exists(options.Target) && Path.GetExtension(options.Target).ToLowerInvariant() is not (".sln" or ".slnx" or ".slnf" or ".csproj" or ".fsproj" or ".vbproj"))
            throw new UsageException($"{options.Target} is not a folder, a solution or a project.");
        return options;
    }

    private static HashSet<string> ReadLibraries(string value)
    {
        var names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(n => n.ToLowerInvariant()).ToHashSet();
        if (names.FirstOrDefault(n => !Libraries.Contains(n)) is { } unknown)
            throw new UsageException($"--only does not know {unknown}. It takes {string.Join(", ", Libraries)}.");
        return names.Count == 0 ? throw new UsageException("--only needs at least one name.") : names;
    }
}
