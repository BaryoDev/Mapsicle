using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;

namespace MappingProbe;

enum Variant { Null, Bare, Nulls, Plain, Parse, NoParse, Extreme, Holes, Linked, MixA, MixB, Deep, Hollow }

/// <summary>Builds objects from a seed. The same seed gives the same object in every process.</summary>
sealed class Filler
{
    public const int UsualBottom = 3;
    const int DeepBottom = 6;
    const int MostObjects = 400;

    public static Type[] ProjectTypes = Array.Empty<Type>();
    public static readonly SortedDictionary<string, int> Trouble = new(StringComparer.Ordinal);

    readonly Variant _variant;
    readonly bool _opposite;
    readonly Stack<object> _above = new();
    ulong _state;
    int Bottom => _variant == Variant.Deep ? DeepBottom : UsualBottom;
    int _made;

    /// <param name="opposite">Every true is false and every false is true, so a constant that happens to be what was there shows.</param>
    public Filler(string seed, Variant variant, bool opposite = false)
    {
        _variant = variant;
        _opposite = opposite;
        _state = Names.Hash(seed + "|" + variant);
    }

    int Next(int limit)
    {
        var z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)((z ^ (z >> 31)) % (ulong)limit);
    }

    T One<T>(params T[] values) => values[Next(values.Length)];

    /// <summary>A mixed object draws a new kind for every member.</summary>
    Variant Kind => _variant is Variant.MixA or Variant.MixB
        ? One(Variant.Plain, Variant.Plain, Variant.Parse, Variant.NoParse, Variant.Extreme, Variant.Holes)
        : _variant;

    // Some code accepts only a date that is still to come.
    int Year => (_variant == Variant.Linked ? 2060 : 2020) + Next(5);

    static void Note(string what)
    {
        Trouble.TryGetValue(what, out var count);
        Trouble[what] = count + 1;
    }

    public object Make(Type type, string name, Type target, int depth)
    {
        // A hollow object is whole itself, and the objects in it, also those in its lists, hold nothing they point to.
        var kind = _variant == Variant.Hollow ? depth < 2 ? Variant.Plain : Variant.Nulls : Kind;
        if (kind == Variant.Bare) return type.IsValueType ? Activator.CreateInstance(type) : null;
        if (kind == Variant.Nulls && (!type.IsValueType || Nullable.GetUnderlyingType(type) != null)) return null;
        if (Nullable.GetUnderlyingType(type) is { } inner) return kind == Variant.Holes && Next(2) == 0 ? null : Make(inner, name, target, depth);
        if (kind == Variant.Holes && !type.IsValueType && Next(2) == 0) return null;
        if (Scalar(type, target, kind, out var scalar)) return scalar;
        if (Element(type, out var element)) return Collection(type, element, target, kind, depth);
        if (type.IsValueType) return IsSystem(type) ? Activator.CreateInstance(type) : Fill(Activator.CreateInstance(type), target, depth + 1);
        if (type == typeof(IServiceProvider) || Library.IsMapper(type)) return Library.Service(type);
        if (depth >= Bottom || _made >= MostObjects || Unfillable(type)) return null;
        if (_variant == Variant.Linked && _above.FirstOrDefault(type.IsInstanceOfType) is { } ancestor) return ancestor;
        return Instance(type, target, depth);
    }

    /// <summary>An object of the type with its members filled, or null when none can be made.</summary>
    public object Instance(Type type, Type target, int depth)
    {
        var instance = Construct(type, depth);
        if (instance is null or Stub) return instance;
        _above.Push(instance);
        try
        {
            return _variant == Variant.Bare ? instance : Fill(instance, target, depth + 1);
        }
        finally
        {
            _above.Pop();
        }
    }

    public object Construct(Type type, int depth)
    {
        _made++;
        if (type.IsArray || type.IsValueType || type == typeof(string)) return Make(type, "", null, depth);
        if (type.IsInterface || type.IsAbstract)
        {
            foreach (var candidate in ProjectTypes.Where(t => t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && type.IsAssignableFrom(t)).Take(5))
            {
                if (Construct(candidate, depth) is { } found) return found;
            }
            if (!type.IsInterface) { Note("no class for abstract " + Names.Of(type)); return null; }
            if (Element(type, out var element)) return Collection(type, element, null, Variant.Plain, depth);
            try { return Stub.Of(type, depth); }
            catch (Exception error) { Note("no stand-in for " + Names.Of(type) + ": " + Names.Short(error)); return null; }
        }
        if (type.ContainsGenericParameters || typeof(Delegate).IsAssignableFrom(type)) return null;
        var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(c => !c.GetParameters().Any(p => p.ParameterType == type || p.ParameterType.IsByRef || p.ParameterType.IsPointer))
            .OrderBy(c => c.GetParameters().Length == 0 ? 0 : 1).ThenBy(c => c.IsPublic ? 0 : 1).ThenBy(c => c.GetParameters().Length).Take(4);
        foreach (var (constructor, withNull) in constructors.SelectMany(c => _variant is Variant.Nulls or Variant.Hollow ? new[] { (c, true), (c, false) } : new[] { (c, false) }))
        {
            try
            {
                var arguments = constructor.GetParameters().Select(p => Argument(p, depth, withNull)).ToArray();
                return constructor.Invoke(BindingFlags.DoNotWrapExceptions, null, arguments, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                // The next constructor may take what this one refused.
            }
        }
        try
        {
            Note("made without a constructor: " + Names.Of(type));
            return FormatterServices.GetUninitializedObject(type);
        }
        catch (Exception error)
        {
            Note("not made: " + Names.Of(type) + ": " + Names.Short(error));
            return null;
        }
    }

    object Argument(ParameterInfo parameter, int depth, bool withNull)
    {
        var type = parameter.ParameterType;
        var value = Make(type, parameter.Name, null, depth + 1);
        // A constructor often refuses null, whatever the kind asked for.
        return value ?? (!withNull && _made < MostObjects && depth < Bottom + 1 && !Unfillable(type) ? new Filler("argument " + parameter.Name, Variant.Plain, _opposite).Make(type, parameter.Name, null, depth + 1) : null);
    }

    object Fill(object instance, Type target, int depth)
    {
        foreach (var (name, type, set, get) in Members(instance.GetType()))
        {
            try
            {
                var hint = Matching(target, name);
                if (set != null)
                {
                    set(instance, Make(type, name, hint, depth));
                }
                else if (get != null && Element(type, out var element) && get(instance) is IEnumerable existing and not Array && !existing.Cast<object>().Any() && existing.GetType().GetMethod("Add", new[] { element }) is { } add)
                {
                    foreach (var item in Items(element, hint, Kind, depth)) add.Invoke(existing, new[] { item });
                }
            }
            catch (Exception)
            {
                // A setter that refuses a value leaves the member as the constructor left it.
            }
        }
        return instance;
    }

    static readonly Dictionary<Type, List<(string, Type, Action<object, object>, Func<object, object>)>> KnownMembers = new();

    static List<(string Name, Type Type, Action<object, object> Set, Func<object, object> Get)> Members(Type type)
    {
        if (KnownMembers.TryGetValue(type, out var known)) return known;
        var found = new SortedDictionary<string, (string, Type, Action<object, object>, Func<object, object>)>(StringComparer.Ordinal);
        const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var level = type; level != null && level != typeof(object) && !IsSystem(level); level = level.BaseType)
        {
            foreach (var property in level.GetProperties(declared))
            {
                if (property.GetIndexParameters().Length > 0 || property.GetMethod is null || !property.GetMethod.IsPublic || found.ContainsKey(property.Name) || property.PropertyType.IsByRefLike || property.PropertyType.IsByRef) continue;
                Action<object, object> set = null;
                if (property.SetMethod != null) set = property.SetValue;
                else if (level.GetField("<" + property.Name + ">k__BackingField", declared) is { } backing && !Element(property.PropertyType, out _)) set = backing.SetValue;
                found[property.Name] = (property.Name, property.PropertyType, set, property.GetValue);
            }
            foreach (var field in level.GetFields(declared).Where(f => f.IsPublic && !f.IsInitOnly))
            {
                found.TryAdd(field.Name, (field.Name, field.FieldType, field.SetValue, field.GetValue));
            }
        }
        return KnownMembers[type] = found.Values.ToList();
    }

    static Type Matching(Type target, string name)
    {
        if (target is null || IsSystem(target)) return null;
        if (Element(target, out var element)) target = element;
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase;
        try { return target.GetProperty(name, any)?.PropertyType ?? target.GetField(name, any)?.FieldType; }
        catch (AmbiguousMatchException) { return null; }
    }

    object Collection(Type type, Type element, Type target, Variant kind, int depth)
    {
        var items = depth >= Bottom && !Simple(element) ? new List<object>() : Items(element, target != null && Element(target, out var hint) ? hint : null, kind, depth);
        if (type.IsArray && type.GetArrayRank() > 1) return Array.CreateInstance(element, new int[type.GetArrayRank()]);
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element));
        foreach (var item in items) list.Add(item);
        if (type.IsArray) { var array = Array.CreateInstance(element, list.Count); list.CopyTo(array, 0); return array; }
        if (type.IsInstanceOfType(list)) return list;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IQueryable<>))
        {
            return typeof(Queryable).GetMethods().Single(m => m.Name == "AsQueryable" && m.IsGenericMethod).MakeGenericMethod(element).Invoke(null, new object[] { list });
        }
        var concrete = type;
        if (type.IsInterface)
        {
            if (element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)) concrete = typeof(Dictionary<,>).MakeGenericType(element.GetGenericArguments());
            else concrete = typeof(HashSet<>).MakeGenericType(element);
            if (!type.IsAssignableFrom(concrete)) return null;
        }
        if (concrete.IsAbstract) return null;
        try
        {
            var made = Activator.CreateInstance(concrete, true);
            var pair = element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>) ? element : null;
            foreach (var item in list)
            {
                if (made is IDictionary dictionary && pair != null) dictionary[pair.GetProperty("Key").GetValue(item)] = pair.GetProperty("Value").GetValue(item);
                else if (made is IList target1) target1.Add(item);
                else typeof(ICollection<>).MakeGenericType(element).GetMethod("Add").Invoke(made, new[] { item });
            }
            return made;
        }
        catch (Exception)
        {
            if (concrete.GetConstructor(new[] { typeof(IEnumerable<>).MakeGenericType(element) }) is { } copy)
            {
                try { return copy.Invoke(new object[] { list }); } catch (Exception) { }
            }
            Note("not made: " + Names.Of(type));
            return null;
        }
    }

    // A JSON token is a list of JSON tokens. A list is not a level of its own, so such a type was
    // made without end, and the runner was out of stack before anything was mapped.
    static bool ListsItself(Type type)
    {
        var seen = new HashSet<Type>();
        while (seen.Add(type))
        {
            if (!Element(type, out type)) return false;
        }
        return true;
    }

    List<object> Items(Type element, Type target, Variant kind, int depth)
    {
        var count = kind switch { Variant.Extreme => 0, Variant.Parse or Variant.Deep => 1, Variant.Holes => Next(3), _ => 2 };
        var items = new List<object>();
        for (var i = 0; i < count; i++)
        {
            object item;
            if (element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            {
                var parts = element.GetGenericArguments();
                var key = Make(parts[0], "Key", null, depth + 1) ?? (parts[0] == typeof(string) ? "key" + i : null);
                if (key is null) continue;
                item = Activator.CreateInstance(element, key, Make(parts[1], "Value", null, depth + 1));
            }
            else item = Make(element, "", target, ListsItself(element) ? depth + 1 : depth);
            // A null inside a list is a case of its own. Everywhere else it would only shorten the list.
            if (item is null && element.IsValueType && Nullable.GetUnderlyingType(element) is null) continue;
            if (item is null && kind != Variant.Holes) continue;
            items.Add(item);
        }
        return items;
    }

    bool Scalar(Type type, Type target, Variant kind, out object value)
    {
        value = null;
        var extreme = kind == Variant.Extreme;
        if (type == typeof(string)) value = Text(target, kind);
        else if (type.IsEnum) value = EnumValue(type, extreme || kind == Variant.NoParse);
        else if (type == typeof(bool)) value = Next(2) == 0 != _opposite;
        else if (type == typeof(char)) value = extreme ? One('\0', '\uffff') : One('a', 'Z', '7');
        else if (type == typeof(byte)) value = extreme ? One<byte>(0, 255) : (byte)Next(100);
        else if (type == typeof(sbyte)) value = extreme ? One<sbyte>(-128, 127) : (sbyte)Next(100);
        else if (type == typeof(short)) value = extreme ? One(short.MinValue, short.MaxValue) : (short)Next(1000);
        else if (type == typeof(ushort)) value = extreme ? One(ushort.MinValue, ushort.MaxValue) : (ushort)Next(1000);
        else if (type == typeof(int)) value = extreme ? One(int.MinValue, int.MaxValue, 0, -1) : Next(1000);
        else if (type == typeof(uint)) value = extreme ? One(uint.MinValue, uint.MaxValue) : (uint)Next(1000);
        else if (type == typeof(long)) value = extreme ? One(long.MinValue, long.MaxValue, 0L, -1L) : (long)Next(1000);
        else if (type == typeof(ulong)) value = extreme ? One(ulong.MinValue, ulong.MaxValue) : (ulong)Next(1000);
        else if (type == typeof(float)) value = extreme ? One(float.MinValue, float.MaxValue, float.NaN, float.PositiveInfinity) : Next(1000) / 8f;
        else if (type == typeof(double)) value = extreme ? One(double.MinValue, double.MaxValue, double.NaN, double.NegativeInfinity, double.Epsilon) : Next(1000) / 8d;
        else if (type == typeof(decimal)) value = extreme ? One(decimal.MinValue, decimal.MaxValue, 0.0000000000000000000000000001m) : Next(100000) / 100m;
        else if (type == typeof(Guid)) value = extreme ? Guid.Empty : new Guid(Next(int.MaxValue), 7, 7, 1, 2, 3, 4, 5, 6, 7, 8);
        else if (type == typeof(DateTime)) value = extreme ? One(DateTime.MinValue, DateTime.MaxValue) : new DateTime(Year, 1 + Next(12), 1 + Next(28), Next(24), Next(60), Next(60), One(DateTimeKind.Unspecified, DateTimeKind.Utc));
        else if (type == typeof(DateTimeOffset)) value = extreme ? One(DateTimeOffset.MinValue, DateTimeOffset.MaxValue) : new DateTimeOffset(Year, 1 + Next(12), 1 + Next(28), Next(24), Next(60), 0, TimeSpan.FromHours(Next(5)));
        else if (type == typeof(TimeSpan)) value = extreme ? One(TimeSpan.MinValue, TimeSpan.MaxValue) : TimeSpan.FromSeconds(Next(200000));
        else if (type == typeof(DateOnly)) value = extreme ? One(DateOnly.MinValue, DateOnly.MaxValue) : new DateOnly(Year, 1 + Next(12), 1 + Next(28));
        else if (type == typeof(TimeOnly)) value = extreme ? One(TimeOnly.MinValue, TimeOnly.MaxValue) : new TimeOnly(Next(24), Next(60));
        else if (type == typeof(object)) value = One<object>("text", 5, 2.5);
        else if (type == typeof(Uri)) value = new Uri("https://example.org/" + Next(100));
        else if (type == typeof(Version)) value = new Version(1, Next(9));
        else if (type == typeof(CultureInfo)) value = CultureInfo.InvariantCulture;
        else if (type == typeof(Type)) value = typeof(string);
        else return false;
        return true;
    }

    object EnumValue(Type type, bool undefined)
    {
        var values = Enum.GetValues(type).Cast<object>().ToArray();
        if (undefined || values.Length == 0) return Enum.ToObject(type, One(99, 113, 0));
        return values[Next(values.Length)];
    }

    string Text(Type target, Variant kind)
    {
        if (kind == Variant.NoParse) return One("", " ", "x1", "12,5,7", "2020-13-45", "not a value", "\u00e9\u4e2d");
        if (kind == Variant.Extreme) return One("", new string('w', 3000), "99999999999999999999999999999999999", "-1");
        target = target is null ? null : Nullable.GetUnderlyingType(target) ?? target;
        // Words where text goes, but what the destination can read where it wants a number or a name. One
        // member that cannot be read fails the whole map, and that is what NoParse is for.
        if (kind != Variant.Parse && (target is null || !target.IsValueType)) return One("alpha", "beta", "gamma", "delta") + Next(100);
        if (target is null) return One("42", "true", "2021-03-04T05:06:07", "12.5", "7b0f6c1e-0000-4000-8000-000000000001", "7");
        if (target.IsEnum && Enum.GetNames(target) is { Length: > 0 } names) return One(names[Next(names.Length)], names[Next(names.Length)].ToLowerInvariant(), "1", names[0] + " ");
        if (target == typeof(bool)) return One("true", "False");
        if (target == typeof(Guid)) return "7b0f6c1e-0000-4000-8000-000000000001";
        if (target == typeof(DateTime) || target == typeof(DateTimeOffset)) return One("2021-03-04T05:06:07", "2021-03-04", "03/04/2021", "2021-03-04T05:06:07Z");
        if (target == typeof(DateOnly)) return "2021-03-04";
        if (target == typeof(TimeSpan) || target == typeof(TimeOnly)) return "05:06:07";
        if (target == typeof(decimal) || target == typeof(double) || target == typeof(float)) return One("12.5", "1,234.5", "-3");
        if (!target.IsPrimitive && !IsSystem(target) && Readable(target) is { } text) return text;
        return One("42", "7", " 8 ");
    }

    static readonly Dictionary<Type, string> KnownTexts = new();

    /// <summary>A text that the project's or a package's own type can be made from, found by trying.</summary>
    static string Readable(Type type)
    {
        if (KnownTexts.TryGetValue(type, out var known)) return known;
        var one = new[] { typeof(string) };
        var parse = type.GetMethod("Parse", BindingFlags.Static | BindingFlags.Public, one);
        var constructor = type.GetConstructor(one);
        return KnownTexts[type] = parse is null && constructor is null ? null : new[] { "42", "7b0f6c1e-0000-4000-8000-000000000001", "507f1f77bcf86cd799439011", "2021-03-04", "12.5", "alpha" }.FirstOrDefault(text =>
        {
            try { return (constructor != null ? constructor.Invoke(new object[] { text }) : parse.Invoke(null, new object[] { text })) != null; }
            catch (Exception) { return false; }
        });
    }

    static bool Simple(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type.IsValueType;

    /// <summary>Framework and database plumbing that no mapping reads, and that would drag in half of a web server.</summary>
    static bool Unfillable(Type type) =>
        typeof(Delegate).IsAssignableFrom(type) || type.IsPointer || type.IsByRefLike || Library.IsPartOfMapper(type) ||
        (IsSystem(type) && !type.IsInterface) ||
        (type.Namespace ?? "").StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
        (type.Namespace ?? "").StartsWith("Microsoft.Extensions", StringComparison.Ordinal);

    public static bool IsSystem(Type type) =>
        (type.Namespace == "System" || (type.Namespace ?? "").StartsWith("System.", StringComparison.Ordinal)) && !ProjectTypes.Contains(type);

    public static bool Element(Type type, out Type element)
    {
        element = null;
        if (type == typeof(string)) return false;
        if (type.IsArray) element = type.GetElementType();
        else
        {
            var face = type.IsInterface && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? type
                : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
            if (face != null) element = face.GetGenericArguments()[0];
            else if (type == typeof(IEnumerable) || type == typeof(IList) || type == typeof(ICollection) || type == typeof(ArrayList)) element = typeof(object);
        }
        return element != null;
    }
}
