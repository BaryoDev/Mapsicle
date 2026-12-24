using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MappingProbe;

/// <summary>What the first run found in a project. The later runs follow it, so all of them map the same pairs.</summary>
sealed class Plan
{
    [JsonPropertyName("library")] public string Library { get; set; }
    [JsonPropertyName("assemblies")] public List<string> Assemblies { get; set; } = new();
    [JsonPropertyName("typesNotLoaded")] public int TypesNotLoaded { get; set; }
    /// <summary>Types with [AutoMap] in assemblies that could not be scanned as a whole.</summary>
    [JsonPropertyName("attributesNotScanned")] public int AttributesNotScanned { get; set; }
    [JsonPropertyName("profiles")] public List<FoundProfile> Profiles { get; set; } = new();
    [JsonPropertyName("configurations")] public List<FoundConfiguration> Configurations { get; set; } = new();

    public static Plan Read(string path) => JsonSerializer.Deserialize<Plan>(File.ReadAllText(path));
    public void Write(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}

sealed class FoundProfile
{
    [JsonPropertyName("type")] public string Type { get; set; }
    /// <summary>"as is", "with stand-ins" or "not made".</summary>
    [JsonPropertyName("made")] public string Made { get; set; }
    [JsonPropertyName("why")] public string Why { get; set; }
}

sealed class FoundConfiguration
{
    /// <summary>"all profiles", "one assembly", "one profile" or "in code".</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; }
    [JsonPropertyName("scan")] public List<string> Scan { get; set; } = new();
    [JsonPropertyName("profiles")] public List<string> Profiles { get; set; } = new();
    [JsonPropertyName("type")] public string Type { get; set; }
    [JsonPropertyName("method")] public string Method { get; set; }
    /// <summary>Empty when it was built. Otherwise why it was not, or why running it again would add nothing.</summary>
    [JsonPropertyName("skipped")] public string Skipped { get; set; } = "";
    [JsonPropertyName("openMapsNotRead")] public string OpenMapsNotRead { get; set; }
    [JsonPropertyName("maps")] public List<FoundMap> Maps { get; set; } = new();
}

sealed class FoundMap
{
    [JsonPropertyName("from")] public string From { get; set; }
    [JsonPropertyName("to")] public string To { get; set; }
    [JsonPropertyName("profile")] public string Profile { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; }
    /// <summary>Set for a pair made from an open generic map, and for one that no pair could be made from.</summary>
    [JsonPropertyName("open")] public string Open { get; set; }
}

static class Discovery
{
    const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static Assembly[] Assemblies { get; private set; }
    static int _typesNotLoaded;

    /// <summary>The project's own assemblies, as the build described them. Packages are not looked at.</summary>
    public static void Load(string dependencies)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(dependencies));
        var own = document.RootElement.GetProperty("libraries").EnumerateObject().Where(l => l.Value.GetProperty("type").GetString() == "project").Select(l => l.Name).ToHashSet();
        var names = document.RootElement.GetProperty("targets").EnumerateObject().SelectMany(t => t.Value.EnumerateObject())
            .Where(l => own.Contains(l.Name) && l.Value.TryGetProperty("runtime", out _))
            .SelectMany(l => l.Value.GetProperty("runtime").EnumerateObject().Select(f => Path.GetFileNameWithoutExtension(f.Name)))
            .Distinct().OrderBy(n => n, StringComparer.Ordinal);
        var loaded = new List<Assembly>();
        foreach (var name in names)
        {
            if (name is "Mapsicle.Compat" or "Mapsicle") continue;
            try { loaded.Add(Assembly.Load(name)); }
            catch (Exception error) { Console.WriteLine("not loaded: " + name + ": " + Names.Short(error)); _typesNotLoaded++; }
        }
        Assemblies = loaded.ToArray();
        Filler.ProjectTypes = Assemblies.SelectMany(Types).OrderBy(t => t.FullName, StringComparer.Ordinal).ToArray();
    }

    static Type[] Types(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error)
        {
            _typesNotLoaded += error.Types.Count(t => t is null);
            return error.Types.Where(t => t != null).ToArray();
        }
    }

    public static Plan Look(HashSet<string> alreadyDone)
    {
        var plan = new Plan { Library = Library.Description, TypesNotLoaded = _typesNotLoaded, Assemblies = Assemblies.Select(a => a.GetName().Name).ToList() };
        var fresh = Assemblies.Where(a => !alreadyDone.Contains(a.GetName().Name)).ToArray();
        var profiles = Assemblies.SelectMany(Types).Where(t => Library.Profile.IsAssignableFrom(t) && !t.IsAbstract).OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        var usable = new List<Type>();
        foreach (var type in profiles)
        {
            var found = new FoundProfile { Type = Names.Write(type), Made = "as is" };
            if (type.ContainsGenericParameters) (found.Made, found.Why) = ("not made", "open generic type");
            else
            {
                var stubs = Stub.Made;
                try
                {
                    if (MakeProfile(type) is null) (found.Made, found.Why) = ("not made", "no constructor accepted what was offered");
                    else if (stubs != Stub.Made || type.GetConstructor(Type.EmptyTypes) is null) found.Made = "with stand-ins";
                }
                catch (Exception error) { (found.Made, found.Why) = ("not made", Names.Short(error)); }
            }
            if (fresh.Contains(type.Assembly)) plan.Profiles.Add(found);
            if (found.Made != "not made") usable.Add(type);
        }

        plan.AttributesNotScanned = fresh.Where(a => For(a, usable.Where(t => t.Assembly == a).ToList()).Scan.Count == 0).Sum(a => Types(a).Count(t => t.IsDefined(Library.AutoMap, false)));
        var signatures = new HashSet<string>();
        if (fresh.Any(a => usable.Any(t => t.Assembly == a) || HasAttributes(a))) AddProfiles(plan, usable, signatures);
        foreach (var method in InlineMethods(fresh))
        {
            plan.Configurations.Add(Try(new FoundConfiguration { Kind = "in code", Name = Names.Of(method.DeclaringType) + "." + method.Name, Type = Names.Write(method.DeclaringType), Method = method.Name }, signatures));
        }
        return plan;
    }

    static bool HasAttributes(Assembly assembly) => Types(assembly).Any(t => t.IsDefined(Library.AutoMap, false));

    static void AddProfiles(Plan plan, List<Type> usable, HashSet<string> signatures)
    {
        var groups = Assemblies.Select(a => For(a, usable.Where(t => t.Assembly == a).ToList())).Where(c => c.Scan.Count + c.Profiles.Count > 0).ToList();
        var all = new FoundConfiguration { Kind = "all profiles", Name = "all profiles", Scan = groups.SelectMany(g => g.Scan).ToList(), Profiles = groups.SelectMany(g => g.Profiles).ToList() };
        plan.Configurations.Add(Try(all, signatures));
        if (all.Skipped == "" || groups.Count + groups.Sum(g => g.Profiles.Count) == 0) return;
        foreach (var group in groups)
        {
            if (groups.Count > 1) plan.Configurations.Add(Try(group, signatures));
            else group.Skipped = "tried";
            if (group.Skipped == "") continue;
            foreach (var type in usable.Where(t => group.Scan.Contains(t.Assembly.GetName().Name) || group.Profiles.Contains(Names.Write(t))))
            {
                plan.Configurations.Add(Try(new FoundConfiguration { Kind = "one profile", Name = Names.Of(type), Profiles = { Names.Write(type) } }, signatures));
            }
        }
    }

    /// <summary>An assembly is scanned, as applications do, unless scanning would fail on a profile that needs dependencies.</summary>
    static FoundConfiguration For(Assembly assembly, List<Type> profiles)
    {
        var name = assembly.GetName().Name;
        var found = new FoundConfiguration { Kind = "one assembly", Name = name };
        var every = Types(assembly).Where(t => Library.Profile.IsAssignableFrom(t) && !t.IsAbstract).ToList();
        if (every.Count == profiles.Count && every.All(t => t.GetConstructor(Type.EmptyTypes) != null) && (every.Count > 0 || HasAttributes(assembly))) found.Scan.Add(name);
        else found.Profiles.AddRange(profiles.Select(Names.Write));
        return found;
    }

    static FoundConfiguration Try(FoundConfiguration found, HashSet<string> signatures)
    {
        try
        {
            var settings = "";
            Build(found, expression => settings = Library.Settings(expression));
            var listed = Library.Maps();
            var maps = listed.Where(m => !m.From.ContainsGenericParameters && !m.To.ContainsGenericParameters).ToList();
            var own = Filler.ProjectTypes.Where(t => Library.Profile.IsAssignableFrom(t)).Select(t => t.FullName).ToHashSet();
            found.Maps = maps.Select(m => new FoundMap { From = Names.Write(m.From), To = Names.Write(m.To), Profile = m.Profile, Name = Names.Of(m.From) + " -> " + Names.Of(m.To) }).ToList();
            // Some versions list open maps with the others and some only keep them in the profile.
            var open = listed.Except(maps).ToHashSet();
            try { open.UnionWith(Library.OpenMaps()); }
            catch (Exception error) { found.OpenMapsNotRead = Names.Short(error); }
            found.Maps.AddRange(open.OrderBy(m => Names.Of(m.From) + " " + Names.Of(m.To), StringComparer.Ordinal).Select(m => Close(m, maps)));
            var signature = settings + "\n" + string.Join("\n", found.Maps.Select(m => m.Profile + " " + m.Name));
            if (found.Maps.Count == 0) found.Skipped = "it has no maps";
            else if (maps.All(m => own.Contains(m.Profile)) && !signatures.Add(signature)) found.Skipped = "the same profiles and settings as an earlier one";
        }
        catch (Exception error)
        {
            found.Skipped = "it cannot be built: " + Names.Short(error);
            found.Maps.Clear();
        }
        return found;
    }

    /// <summary>Fills the type parameters of an open map from the first closed map that fits.</summary>
    static FoundMap Close((Type From, Type To, string Profile) open, List<(Type From, Type To, string Profile)> closed)
    {
        var name = Names.Of(open.From) + " -> " + Names.Of(open.To);
        foreach (var (from, to) in closed.Where(m => !m.From.IsGenericType && !m.To.IsGenericType).Select(m => (m.From, m.To)).Take(20).Append((typeof(string), typeof(string))).Append((typeof(int), typeof(int))))
        {
            try
            {
                Type Fill(Type type, Type with) => type.IsGenericTypeDefinition ? type.MakeGenericType(Enumerable.Repeat(with, type.GetGenericArguments().Length).ToArray()) : type;
                var (source, target) = (Fill(open.From, from), Fill(open.To, to));
                return new FoundMap { From = Names.Write(source), To = Names.Write(target), Profile = open.Profile, Name = Names.Of(source) + " -> " + Names.Of(target), Open = name };
            }
            catch (ArgumentException)
            {
                // A constraint refused these types.
            }
        }
        return new FoundMap { Name = name, Profile = open.Profile, Open = "no types fit its constraints" };
    }

    static object MakeProfile(Type type) =>
        type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) is { } simple
            ? simple.Invoke(BindingFlags.DoNotWrapExceptions, null, null, null)
            : type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Length == 0 ? null : WithDependencies(type);

    static object WithDependencies(Type type)
    {
        Exception last = null;
        foreach (var constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(c => c.GetParameters().Length))
        {
            try
            {
                var filler = new Filler("profile " + type.FullName, Variant.Plain);
                return constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, constructor.GetParameters().Select(p => filler.Make(p.ParameterType, p.Name, null, 0)).ToArray(), null);
            }
            catch (Exception error) { last = error; }
        }
        throw last;
    }

    /// <summary>
    /// Every method that takes the configuration expression, which is what a lambda given to AddAutoMapper or to
    /// MapperConfiguration compiles to, and what a static Configure method is.
    /// </summary>
    static IEnumerable<MethodInfo> InlineMethods(Assembly[] assemblies) =>
        assemblies.SelectMany(Types).Where(t => !t.ContainsGenericParameters && !Library.Profile.IsAssignableFrom(t)).SelectMany(Own).Where(IsConfiguration)
            .OrderBy(m => m.DeclaringType.FullName, StringComparer.Ordinal).ThenBy(m => m.Name, StringComparer.Ordinal);

    static MethodInfo[] Own(Type type)
    {
        try { return type.GetMethods(Declared); }
        catch (Exception) { return Array.Empty<MethodInfo>(); }
    }

    static bool IsConfiguration(MethodInfo method)
    {
        try
        {
            if (method.IsAbstract || method.ContainsGenericParameters || method.ReturnType != typeof(void)) return false;
            var parameters = method.GetParameters();
            return parameters.Length is 1 or 2 && parameters[^1].ParameterType == Library.ConfigurationExpression && (parameters.Length == 1 || parameters[0].ParameterType == typeof(IServiceProvider));
        }
        catch (Exception) { return false; }
    }

    public static void Build(FoundConfiguration found, Action<object> after = null)
    {
        Library.Build(expression =>
        {
            if (found.Kind == "in code") Run(found, expression);
            else
            {
                if (found.Scan.Count > 0) Library.Scan(expression, found.Scan.Select(Library.Resolve).ToArray());
                foreach (var profile in found.Profiles) Library.AddProfile(expression, MakeProfile(Library.Read(profile)));
            }
            after?.Invoke(expression);
        });
    }

    static void Run(FoundConfiguration found, object expression)
    {
        var type = Library.Read(found.Type);
        var method = type.GetMethods(Declared).FirstOrDefault(m => m.Name == found.Method && IsConfiguration(m)) ?? throw new MissingMethodException("the build has no " + found.Name);
        var target = method.IsStatic ? null : new Filler("holder " + type.FullName, Variant.Plain).Instance(type, null, 0);
        var arguments = method.GetParameters().Length == 1 ? new[] { expression } : new[] { new Library.Services(), expression };
        method.Invoke(target, BindingFlags.DoNotWrapExceptions, null, arguments, null);
    }
}
