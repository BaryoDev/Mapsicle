using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MappingProbe;

/// <summary>
/// MappingProbe look  (plan file) (assembly names already looked at, separated by commas)
/// MappingProbe run   (plan file) (results file) [the last case that ran] [maps to leave out from there, separated by commas]
///
/// It sits in the project's own output folder and runs with the project's own dependency file.
/// </summary>
static class Program
{
    static readonly int Slowest = int.Parse(Environment.GetEnvironmentVariable("PROBE_SLOWEST") ?? "40");
    static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly object Gate = new();
    static StreamWriter _out;
    static string _case = "start";
    static DateTime _since = DateTime.UtcNow;

    static int Main(string[] arguments)
    {
        new Thread(Watch) { IsBackground = true }.Start();
        // An assembly put next to the project's own after the build is not in its dependency file.
        System.Runtime.Loader.AssemblyLoadContext.Default.Resolving += (context, name) =>
            Path.Combine(AppContext.BaseDirectory, name.Name + ".dll") is var path && File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        Library.Load();
        Discovery.Load(Directory.GetFiles(AppContext.BaseDirectory, "*.deps.json").Single(f => Path.GetFileName(f) == Environment.GetEnvironmentVariable("PROBE_DEPS")));
        if (arguments[0] == "look")
        {
            Discovery.Look(arguments.Length > 2 ? arguments[2].Split(',').ToHashSet() : new()).Write(arguments[1]);
            return 0;
        }
        _out = new StreamWriter(new FileStream(arguments[2], FileMode.Append, FileAccess.Write)) { AutoFlush = true };
        Run(Plan.Read(arguments[1]), arguments.Length > 3 ? arguments[3] : null, arguments.Length > 4 ? arguments[4].Split(',').ToHashSet() : new());
        Write(new { done = true, library = Library.Description, trouble = Filler.Trouble, standIns = Stub.Made });
        return 0;
    }

    static void Write(object line)
    {
        lock (Gate) _out?.WriteLine(JsonSerializer.Serialize(line, Json));
    }

    static void Watch()
    {
        while (true)
        {
            Thread.Sleep(1000);
            if ((DateTime.UtcNow - _since).TotalSeconds < (_case == "start" ? 240 : Slowest)) continue;
            Write(new { hang = _case });
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }
    }

    /// <summary>
    /// A stack overflow or a hang ends the process, so the caller starts it again with the case that did it, and
    /// everything up to that case is passed over. A map that hung often enough is left out for the rest of the run.
    /// </summary>
    static void Run(Plan plan, string fatal, HashSet<string> leaveOut)
    {
        var passing = fatal != null;
        for (var c = passing ? int.Parse(fatal.Split('/')[0]) : 0; c < plan.Configurations.Count; c++)
        {
            var configuration = plan.Configurations[c];
            if (configuration.Skipped != "" && !configuration.Skipped.StartsWith("it cannot be built", StringComparison.Ordinal)) continue;
            var build = c + "/build";
            if (fatal == build) { fatal = null; passing = false; continue; }
            Start(build);
            Altered(c, false);
            var lines = Failure(() => Discovery.Build(configuration));
            var built = lines.Count == 0;
            if (built)
            {
                lines.AddRange(Library.Maps().Where(m => !m.From.ContainsGenericParameters && !m.To.ContainsGenericParameters).Select(m => "map " + Names.Of(m.From) + " -> " + Names.Of(m.To) + "\t" + (m.Profile.StartsWith("AutoMapper.", StringComparison.Ordinal) ? "in code" : m.Profile)));
                var invalid = Failure(Library.Validate);
                lines.AddRange(invalid.Count == 0 ? new[] { "validation\tvalid" } : invalid.Select(line => "validation " + line));
            }
            if (!passing) Write(new { id = build, v = lines });
            if (!built) continue;
            for (var m = 0; m < configuration.Maps.Count; m++)
            {
                var map = configuration.Maps[m];
                if (map.From is null) continue;
                Type from = null, to = null;
                var missing = Failure(() => (from, to) = (Library.Read(map.From), Library.Read(map.To)));
                var derived = missing.Count > 0 ? Array.Empty<Type>() : Filler.ProjectTypes.Where(t => t != from && t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && from.IsAssignableFrom(t))
                    .OrderBy(t => configuration.Maps.Any(other => other.From == Names.Write(t)) ? 0 : 1).ToArray();
                foreach (var (operation, variant) in Cases())
                {
                    if (operation == "derived" && derived.Length == 0) continue;
                    var id = c + "/" + m + "/" + operation + "/" + variant;
                    if (passing) { passing = id != fatal; continue; }
                    if (leaveOut.Contains(c + "/" + m)) { Write(new { id, skip = "left out, because the map did not come back" }); continue; }
                    if (missing.Count > 0) { Write(new { id, skip = "a type is missing: " + missing[1] }); continue; }
                    Start(id);
                    One(id, from, to, operation, variant, operation == "derived" ? derived[(int)variant % derived.Length] : from);
                }
                Altered(c, true);
            }
        }
    }

    /// <summary>A drop-in changed by faults.py says which maps its fault applies to. No other build leaves anything here.</summary>
    static void Altered(int configuration, bool write)
    {
        if (AppDomain.CurrentDomain.GetData("probe.altered") is not System.Collections.Concurrent.ConcurrentDictionary<(Type, Type, string), bool> pairs || pairs.IsEmpty) return;
        if (write) Write(new { c = configuration, altered = pairs.Keys.Select(pair => Names.Of(pair.Item1) + " -> " + Names.Of(pair.Item2)).ToArray(), faults = pairs.Keys.Select(pair => pair.Item3).Distinct().ToArray() });
        pairs.Clear();
    }

    // "derived" hands over an object of a derived type as its base. "items" passes what a map asks the context for.
    static IEnumerable<(string, Variant)> Cases()
    {
        foreach (var operation in new[] { "new", "existing", "project", "derived" })
        {
            foreach (var variant in Enum.GetValues<Variant>())
            {
                if (operation is "new" or "existing" || variant != Variant.Null) yield return (operation, variant);
            }
        }
        yield return ("list", Variant.MixA);
        foreach (var variant in new[] { Variant.Nulls, Variant.Plain, Variant.MixB }) yield return ("items", variant);
    }

    static void Start(string id)
    {
        _case = id;
        _since = DateTime.UtcNow;
        Write(new { s = id });
    }

    static List<string> Failure(Action action)
    {
        try { action(); return new(); }
        catch (Exception error) { return Names.Error(error).ToList(); }
    }

    static object Source(Type from, Type to, Variant variant)
    {
        if (variant == Variant.Null) return null;
        var filler = new Filler(Names.Of(from) + " to " + Names.Of(to), variant);
        var simple = from.IsValueType || from == typeof(string) || from == typeof(object) || Filler.Element(from, out _);
        return simple ? filler.Make(from, "", to, 0) : filler.Instance(from, to, 0);
    }

    static void One(string id, Type from, Type to, string operation, Variant variant, Type given)
    {
        object source, input, old = null;
        try
        {
            source = input = Source(given, to, variant);
            if (operation is "project" or "list")
            {
                var items = operation == "project" ? new[] { source } : Enum.GetValues<Variant>().Where(v => v is not Variant.Null).Select(v => Source(from, to, v)).Where(s => s != null).ToArray();
                var array = Array.CreateInstance(from, items.Length);
                for (var i = 0; i < items.Length; i++) array.SetValue(items[i], i);
                input = array;
            }
            if (source is null && variant != Variant.Null && operation != "list") { Write(new { id, skip = "no source object can be made" }); return; }
            if (operation == "existing")
            {
                // Half of the time each flag is the other way round.
                var filler = new Filler("old " + Names.Of(to), Variant.Plain, variant != Variant.Null && (int)variant % 2 == 0);
                old = to.IsValueType || Filler.Element(to, out _) ? filler.Make(to, "", null, 0) : to.IsAbstract || to == typeof(string) ? null : filler.Instance(to, null, 0);
                if (old is null) { Write(new { id, skip = "no destination object can be made" }); return; }
            }
        }
        catch (Exception error) { Write(new { id, skip = "making the objects failed: " + Names.Short(error) }); return; }

        var before = Dump.Of(input);
        var sources = ("source", Dump.Paths(input));
        var olds = ("destination", old is null ? new() : Dump.Paths(old));
        List<string> lines;
        var cut = before.Cut;
        try
        {
            var result = operation switch
            {
                "new" or "derived" => Library.Map(input, from, to),
                "items" => Library.MapWithItems(input, from, to),
                "existing" => Library.Map(input, old, from, to),
                "project" => Library.Project((Array)input, from, to).Cast<object>().ToList(),
                _ => Library.Map(input, typeof(IEnumerable<>).MakeGenericType(from), typeof(IEnumerable<>).MakeGenericType(to)),
            };
            var dump = Dump.Of(result, olds, sources);
            lines = dump.Lines;
            cut |= dump.Cut;
        }
        catch (Exception error) { lines = Names.Error(error).ToList(); }
        // Mapping should not touch what it reads, and a failed map can leave the old destination half filled.
        var source2 = Dump.Of(input).Lines;
        if (!source2.SequenceEqual(before.Lines)) lines.Add("the source afterwards\t" + Hash(source2));
        if (old != null && lines.Count > 0 && lines[0].StartsWith("throws", StringComparison.Ordinal)) lines.AddRange(Dump.Of(old, ("source", sources.Item2)).Lines.Select(l => "left behind" + l));
        Write(new { id, src = Hash(before.Lines), cut, v = lines });
    }

    static string Hash(List<string> lines) => Names.Hash(string.Join("\n", lines)).ToString("x16");
}
