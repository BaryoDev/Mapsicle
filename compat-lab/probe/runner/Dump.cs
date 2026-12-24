using System.Collections;
using System.Globalization;
using System.Reflection;

namespace MappingProbe;

/// <summary>
/// Writes an object as lines of path and value. It reads fields and not properties, so looking changes nothing,
/// and it says where an object is one the source or the old destination already held.
/// </summary>
sealed class Dump
{
    const int MostLines = 3000, MostItems = 50, Deepest = 14;

    readonly List<string> _lines = new();
    readonly Dictionary<object, string> _seen = new(ReferenceEqualityComparer.Instance);
    readonly (string Name, Dictionary<object, string> Paths)[] _known;

    public bool Cut { get; private set; }

    Dump((string, Dictionary<object, string>)[] known) => _known = known;

    public static (List<string> Lines, bool Cut) Of(object value, params (string, Dictionary<object, string>)[] known)
    {
        var dump = new Dump(known);
        dump.Walk(value, "", 0);
        return (dump._lines, dump.Cut);
    }

    /// <summary>Where each object inside the value sits.</summary>
    public static Dictionary<object, string> Paths(object value)
    {
        var dump = new Dump(Array.Empty<(string, Dictionary<object, string>)>());
        dump.Walk(value, "", 0);
        return dump._seen;
    }

    void Line(string path, string text)
    {
        if (_lines.Count < MostLines) _lines.Add(path + "\t" + text);
        else Cut = true;
    }

    void Walk(object value, string path, int depth)
    {
        if (value is null) { Line(path, "null"); return; }
        var type = value.GetType();
        var name = Names.Of(type);
        if (Text(value, type) is { } text) { Line(path, name + " " + text); return; }
        if (value is Type described) { Line(path, "type " + Names.Of(described)); return; }
        if (value is Delegate) { Line(path, "delegate " + name); return; }
        if (!type.IsValueType)
        {
            if (_seen.TryGetValue(value, out var earlier)) { Line(path, "same object as result" + earlier); return; }
            _seen[value] = path;
            foreach (var (whose, paths) in _known)
            {
                if (paths.TryGetValue(value, out var there)) name += " (the object at " + whose + there + ")";
            }
        }
        if (value is Stub stub) { Line(path, "stand-in for " + Names.Of(stub.Face)); return; }
        if (Library.IsPartOfMapper(type)) { Line(path, "part of the mapper"); return; }
        if (depth > Deepest) { Line(path, name + " deeper than looked"); Cut = true; return; }
        if (Cut) return;
        if (value is Hashtable || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Concurrent.ConcurrentDictionary<,>))) { Table((IDictionary)value, name, path, depth); return; }
        if (value is IEnumerable many) { Line(path, name); Items(many, path, depth); if (Filler.IsSystem(type) || type.IsArray) return; }
        else if (type.Assembly.IsDynamic) { Line(path, name); Properties(value, type, path, depth); return; }
        else if (Filler.IsSystem(type) && !IsPlain(type)) { Line(path, name + " " + OwnText(value)); return; }
        else Line(path, name);
        Fields(value, type, path, depth);
    }

    /// <summary>What an object says of itself. One that was made without its constructor can throw instead.</summary>
    static string OwnText(object value)
    {
        try { return Names.Clean(value.ToString()); }
        catch (Exception error) { return "whose text throws " + Names.Short(error); }
    }

    static bool IsPlain(Type type) => type.FullName.StartsWith("System.Tuple", StringComparison.Ordinal) || type.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal)
        || type.FullName.StartsWith("System.Collections.Generic.KeyValuePair", StringComparison.Ordinal);

    void Items(IEnumerable many, string path, int depth)
    {
        var index = 0;
        try
        {
            foreach (var item in many)
            {
                if (index == MostItems) { Cut = true; break; }
                Walk(item, path + "[" + index++ + "]", depth + 1);
            }
            Line(path + ".count", index.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception error)
        {
            foreach (var line in Names.Error(error)) _lines.Add(path + ".reading " + line);
        }
    }

    /// <summary>These tables come in another order in every process, so they are written by key, or as a number when the keys have no text.</summary>
    void Table(IDictionary table, string name, string path, int depth)
    {
        Line(path, name + " of " + table.Count);
        var entries = table.Keys.Cast<object>().Select(key => (Key: Text(key, key.GetType()), Value: table[key])).ToList();
        if (entries.Any(entry => entry.Key is null)) return;
        foreach (var (key, value) in entries.OrderBy(entry => entry.Key, StringComparer.Ordinal).Take(MostItems)) Walk(value, path + "[" + key + "]", depth + 1);
    }

    void Properties(object value, Type type, string path, int depth)
    {
        foreach (var property in type.GetProperties().Where(p => p.GetIndexParameters().Length == 0 && p.CanRead).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            object member;
            try { member = property.GetValue(value); }
            catch (Exception error) { Line(path + "." + property.Name, "throws " + Names.Short(error)); continue; }
            Walk(member, path + "." + property.Name, depth + 1);
        }
    }

    static readonly Dictionary<Type, (string, FieldInfo)[]> KnownFields = new();

    void Fields(object value, Type type, string path, int depth)
    {
        if (!KnownFields.TryGetValue(type, out var fields))
        {
            var found = new List<(string, FieldInfo)>();
            var level = 0;
            for (var at = type; at != null && at != typeof(object) && !(Filler.IsSystem(at) && !IsPlain(at)); at = at.BaseType, level++)
            {
                foreach (var field in at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var name = field.Name.StartsWith('<') && field.Name.IndexOf('>') is var end and > 1 ? field.Name[1..end] : field.Name;
                    found.Add((found.Any(f => f.Item1 == name) ? name + "^" + level : name, field));
                }
            }
            KnownFields[type] = fields = found.OrderBy(f => f.Item1, StringComparer.Ordinal).ToArray();
        }
        foreach (var (name, field) in fields)
        {
            if (field.FieldType.IsPointer || field.FieldType.IsByRefLike) continue;
            Walk(field.GetValue(value), path + "." + name, depth + 1);
        }
    }

    static string Text(object value, Type type) => value switch
    {
        string text => Quote(text),
        Enum number => Convert.ToString(Convert.ChangeType(number, Enum.GetUnderlyingType(type), CultureInfo.InvariantCulture), CultureInfo.InvariantCulture),
        char letter => ((int)letter).ToString(CultureInfo.InvariantCulture),
        DateTime time => time.ToString("O", CultureInfo.InvariantCulture) + " " + time.Kind,
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        DateOnly day => day.ToString("O", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("O", CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        Guid or TimeSpan or Uri or Version or CultureInfo or decimal or System.Numerics.BigInteger => Convert.ToString(value, CultureInfo.InvariantCulture),
        _ => type.IsPrimitive ? Convert.ToString(value, CultureInfo.InvariantCulture) : null,
    };

    static string Quote(string text) => text.Length <= 400 ? "\"" + text + "\"" : "\"" + text[..200] + "\" and more, " + text.Length + " letters, hash " + Names.Hash(text);
}
