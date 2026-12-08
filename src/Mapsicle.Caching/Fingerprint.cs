using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
#if NET5_0_OR_GREATER
using System.Runtime.InteropServices;
#endif
using System.Security.Cryptography;
using System.Text;

namespace Mapsicle.Caching
{
    /// <summary>
    /// A complete, unambiguous description of an object graph as the mapper sees it: every public
    /// instance property and field, recursively, with the runtime type of each value.
    /// </summary>
    /// <remarks>
    /// Cache keys used to be a JSON hash, which dropped [JsonIgnore] members and public fields,
    /// threw on cycles and was cut to 48 bits, so two sources the mapper would map differently
    /// could share a key and one caller got the other's result. Two equal fingerprints mean the
    /// mapper read the same values. Lengths prefix every string, so no value can imitate structure.
    ///
    /// A value is described by its public members only when they are provably its whole state.
    /// Every value used to be described that way, so a JsonElement was its ValueKind and a
    /// BigInteger its Sign and four flags, two sources differing only in such a member had equal
    /// fingerprints, and the second caller received the first caller's result. A type that keeps
    /// state anywhere else now has no fingerprint at all, unless it is listed here with a text
    /// that is exact.
    ///
    /// A collection is its items only for the framework types listed here, and only together with
    /// the comparer it looks them up by. The destination is handed the source's collection, so a
    /// dictionary that ignores case and one that does not are two values even with equal items.
    /// </remarks>
    internal static class Fingerprint
    {
        private const int MaxDepth = 64;
        private const int MaxNodes = 100_000;

        private const string InlineArray = "System.Runtime.CompilerServices.InlineArrayAttribute";

        private static readonly ConcurrentDictionary<Type, Shape> Shapes = new ConcurrentDictionary<Type, Shape>();

        private static readonly ConcurrentDictionary<Type, object?> DefaultComparers = new ConcurrentDictionary<Type, object?>();

        /// <summary>
        /// Returns null when the graph cannot be described completely: too deep, too large, a
        /// getter that throws, a type with no public state to read, or a value that keeps state
        /// its public members do not show. Callers must then skip the cache rather than guess.
        /// </summary>
        public static string? Create(object value, Type destType, string lane)
        {
            var writer = new Writer();
            writer.Text(lane);
            writer.Text(destType.AssemblyQualifiedName ?? destType.FullName ?? destType.Name);
            return writer.Value(value, 0) ? writer.ToString() : null;
        }

        // The UTF-16 code units as they are. Encoding them, as UTF-8 or as UTF-16, turns every
        // unpaired surrogate into U+FFFD, so two fingerprints that differed only there hashed to
        // one key.
        public static string Hash(string fingerprint)
        {
#if NET5_0_OR_GREATER
            var hash = SHA256.HashData(MemoryMarshal.AsBytes(fingerprint.AsSpan()));
#else
            var bytes = new byte[fingerprint.Length * 2];
            for (var i = 0; i < fingerprint.Length; i++)
            {
                bytes[2 * i] = (byte)fingerprint[i];
                bytes[(2 * i) + 1] = (byte)(fingerprint[i] >> 8);
            }

            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(bytes);
#endif
            var sb = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        private static bool IsLeaf(Type type) =>
            type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
            || type == typeof(Guid);

        // A floating point number is written from its bits, since "R" writes every NaN as NaN
        // whatever it carries.
        private static string LeafText(object value) => value switch
        {
            double d => BitConverter.DoubleToInt64Bits(d).ToString("x", CultureInfo.InvariantCulture),
#if NETSTANDARD2_0
            float f => BitConverter.ToInt32(BitConverter.GetBytes(f), 0).ToString("x", CultureInfo.InvariantCulture),
#else
            float f => BitConverter.SingleToInt32Bits(f).ToString("x", CultureInfo.InvariantCulture),
#endif
            decimal m => DecimalText(m),
            DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            Enum e => EnumText(e),
            Uri u => UriText(u),
#if NET7_0_OR_GREATER
            Half h => BitConverter.HalfToInt16Bits(h).ToString("x", CultureInfo.InvariantCulture),
#endif
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

        // A decimal's text keeps every digit and the scale, so 1.0 and 1.00 differ. It drops one
        // thing, the sign of a zero, and writing all four ints of the value instead made every
        // decimal's text longer for that one case.
        private static string DecimalText(decimal value)
        {
            var text = value.ToString(CultureInfo.InvariantCulture);
            if (value != 0m) return text;

#if NET5_0_OR_GREATER
            return decimal.IsNegative(value) ? "-" + text : text;
#else
            return decimal.GetBits(value)[3] < 0 ? "-" + text : text;
#endif
        }

        // Enum.ToString("D") writes the sign in the thread's culture. Where that sign is empty,
        // -1 and 1 had one text.
        private static string EnumText(Enum value) =>
            value.GetTypeCode() == TypeCode.UInt64
                ? Convert.ToUInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                : Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

        private static string UriText(Uri uri)
        {
            // Throws for a Uri built with DangerousDisablePathAndQueryCanonicalization. Nothing
            // public says one was, and its members answer differently for the same text.
            if (uri.IsAbsoluteUri) uri.GetComponents(UriComponents.Path, UriFormat.UriEscaped);

            return uri.OriginalString + (uri.UserEscaped ? "e" : "c") + (uri.IsAbsoluteUri ? "a" : "r");
        }

        /// <summary>
        /// How one runtime type is described. Worked out once per type: the reflection here must
        /// never run per call.
        /// </summary>
        private sealed class Shape
        {
            public static readonly Shape Opaque = new Shape(Array.Empty<MemberInfo>());
            public static readonly Shape ExactText = new Shape(Array.Empty<MemberInfo>());
            public static readonly Shape RoundTripText = new Shape(Array.Empty<MemberInfo>());

            public Shape(MemberInfo[] members, bool items = false, MemberInfo? wraps = null, PropertyInfo[]? comparers = null)
            {
                Members = members;
                Items = items;
                Wraps = wraps;
                Comparers = comparers ?? Array.Empty<PropertyInfo>();
            }

            public MemberInfo[] Members { get; }

            /// <summary>The value is enumerated, and what it yields is part of its description.</summary>
            public bool Items { get; }

            /// <summary>The one collection the value is a view of, described in its place.</summary>
            public MemberInfo? Wraps { get; }

            public PropertyInfo[] Comparers { get; }
        }

        /// <summary>What a framework collection holds besides its items, and where to read it.</summary>
        private sealed class Collection
        {
            public static readonly Collection OfItems = new Collection(null);
            public static readonly Collection OverItsOnlyField = new Collection("");

            private Collection(string? wraps, params string[] comparers)
            {
                Wraps = wraps;
                Comparers = comparers;
            }

            public string? Wraps { get; }

            public string[] Comparers { get; }

            public static Collection Over(string property) => new Collection(property);

            public static Collection ComparedBy(params string[] properties) => new Collection(null, properties);
        }

        private static Shape ShapeOf(Type type) => Shapes.GetOrAdd(type, Describe);

        private static Shape Describe(Type type)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            if (HasExactText(type)) return Shape.ExactText;
            if (HasRoundTripText(type)) return Shape.RoundTripText;
            if (type.IsArray) return IsItsItems(type) ? new Shape(Array.Empty<MemberInfo>(), items: true) : Shape.Opaque;

            // What a collection expression becomes behind IEnumerable<T>, IReadOnlyCollection<T>
            // or IReadOnlyList<T>: a class no source can name, around one array, list or item.
            if (type.FullName?.StartsWith("<>z__ReadOnly", StringComparison.Ordinal) == true
                && type.GetFields(all) is { Length: 1 } only)
            {
                return new Shape(Array.Empty<MemberInfo>(), wraps: only[0]);
            }

            // A user type built on a framework collection is checked from itself up to that base,
            // since members it adds might be mapped.
            Type? collection = null;
            Collection? kind = null;
            for (var t = type; t != null && kind is null; t = t.BaseType)
            {
                kind = CollectionOf(t);
                if (kind != null) collection = t;
            }

            var members = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
                .Cast<MemberInfo>()
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                .Where(m => collection is null || m.DeclaringType?.IsAssignableFrom(collection) != true)
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ToArray();

            if (IsItsProperties(type)) return new Shape(members);

            for (var t = type; t != null && t != collection; t = t.BaseType)
            {
                // Storage the fields do not account for: a declared size, a fixed buffer or an
                // inline array, which reflection shows as its first element only.
                if (t.StructLayoutAttribute is { Size: > 0 }) return Shape.Opaque;
                if (t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == InlineArray)) return Shape.Opaque;

                foreach (var field in t.GetFields(all | BindingFlags.DeclaredOnly))
                {
                    if (!IsShown(field, t, members)) return Shape.Opaque;
                }
            }

            // Not a listed collection, so its fields are all shown and its members say everything
            // about it. It is not enumerated even when it can be: the mapper copies it by reference
            // without reading it, and reading a sequence can change it or never end.
            if (collection is null || kind is null) return new Shape(members);

            if (kind.Wraps != null)
            {
                MemberInfo? wraps = kind.Wraps.Length > 0
                    ? collection.GetProperty(kind.Wraps, all | BindingFlags.DeclaredOnly)
                    : collection.GetFields(all) is { Length: 1 } field ? field[0] : null;
                return wraps is null ? Shape.Opaque : new Shape(members, wraps: wraps);
            }

            var comparers = new PropertyInfo[kind.Comparers.Length];
            for (var i = 0; i < comparers.Length; i++)
            {
                // No way to read the comparer on this runtime, so no way to tell two such
                // collections apart.
                var comparer = collection.GetProperty(kind.Comparers[i], all | BindingFlags.DeclaredOnly);
                if (comparer is null) return Shape.Opaque;
                comparers[i] = comparer;
            }

            return new Shape(members, items: true, comparers: comparers);
        }

        // Framework values whose LeafText is their whole value. A subclass is not on the list,
        // except the ones the framework itself hands out for IPAddress.Loopback and the like.
        private static bool HasExactText(Type type) =>
            type == typeof(BigInteger) || type == typeof(Version) || type == typeof(Uri)
            || (typeof(IPAddress).IsAssignableFrom(type) && type.Assembly == typeof(IPAddress).Assembly)
#if NET7_0_OR_GREATER
            || type == typeof(Half) || type == typeof(Int128) || type == typeof(UInt128)
#endif
            ;

        // DateOnly and TimeOnly, whose "O" text is exact and whose default text drops the seconds.
        // They are matched by name because the netstandard2.0 build cannot refer to them, and that
        // is the build an app on .NET 6 or 7 loads. There they had stopped being cached.
        private static bool HasRoundTripText(Type type) =>
            type.Assembly == typeof(object).Assembly
            && (type.FullName == "System.DateOnly" || type.FullName == "System.TimeOnly");

        // Framework types that keep their state in private fields and show all of it through
        // public properties. Dictionaries enumerate as the first two.
        private static bool IsItsProperties(Type type)
        {
            if (type == typeof(DictionaryEntry) || type == typeof(Complex)) return true;
            if (!type.IsGenericType) return false;

            var definition = type.GetGenericTypeDefinition();
            return definition == typeof(KeyValuePair<,>)
                || definition == typeof(Tuple<>) || definition == typeof(Tuple<,>) || definition == typeof(Tuple<,,>)
                || definition == typeof(Tuple<,,,>) || definition == typeof(Tuple<,,,,>) || definition == typeof(Tuple<,,,,,>)
                || definition == typeof(Tuple<,,,,,,>) || definition == typeof(Tuple<,,,,,,,>);
        }

        // An array of more than one dimension, or one that does not start at zero, has a shape its
        // items do not show.
        private static bool IsItsItems(Type array) =>
            array.GetArrayRank() == 1 && array.Name.EndsWith("[]", StringComparison.Ordinal);

        // The framework collections that are their items, each with what else it holds that a
        // caller can see: the comparer it finds items by, or the collection it is a view of.
        //
        // The list is of types, not of namespaces. Any assembly can declare a type in
        // System.Collections.Generic, and the iterator behind BlockingCollection's
        // GetConsumingEnumerable is nested in one: trusted by its namespace, describing it took
        // every item from the collection and then waited for more. A NameValueCollection yields
        // keys and no values, a grouping hides its key. What is not listed is judged by its fields
        // like any other type, and a framework collection keeps its fields private.
        //
        // Left out on purpose: BlockingCollection (whether it still takes items, its bound),
        // ConcurrentBag (which thread holds what), ObservableCollection (its subscribers), the
        // frozen collections, and the non-generic SortedList, whose comparer nothing public shows.
        private static Collection? CollectionOf(Type type)
        {
            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;

            if (definition == typeof(List<>) || definition == typeof(LinkedList<>)
                || definition == typeof(Queue<>) || definition == typeof(Stack<>)
                || definition == typeof(ConcurrentQueue<>) || definition == typeof(ConcurrentStack<>)
                || definition == typeof(ArrayList) || definition == typeof(Queue) || definition == typeof(Stack)
                || definition == typeof(BitArray))
            {
                return Collection.OfItems;
            }

            if (definition == typeof(Dictionary<,>) || definition == typeof(HashSet<>)
                || definition == typeof(SortedSet<>) || definition == typeof(SortedDictionary<,>)
                || definition == typeof(SortedList<,>) || definition == typeof(ConcurrentDictionary<,>))
            {
                return Collection.ComparedBy("Comparer");
            }

            if (definition == typeof(Hashtable)) return Collection.ComparedBy("EqualityComparer");

            // Each holds whatever list or dictionary it was given, and that one may be anything.
            if (definition == typeof(Collection<>) || definition == typeof(ReadOnlyCollection<>)) return Collection.Over("Items");
            if (definition == typeof(ReadOnlyDictionary<,>)) return Collection.Over("Dictionary");

            if (definition == typeof(Dictionary<,>.KeyCollection) || definition == typeof(Dictionary<,>.ValueCollection))
            {
                return Collection.OverItsOnlyField;
            }

            // Not referenced by the netstandard2.0 build, so found by name, in the assembly the
            // framework ships them in.
            if (definition.Assembly.GetName().Name != "System.Collections.Immutable") return null;

            switch (definition.FullName)
            {
                case "System.Collections.Immutable.ImmutableArray`1":
                case "System.Collections.Immutable.ImmutableList`1":
                case "System.Collections.Immutable.ImmutableQueue`1":
                case "System.Collections.Immutable.ImmutableStack`1":
                    return Collection.OfItems;
                case "System.Collections.Immutable.ImmutableHashSet`1":
                case "System.Collections.Immutable.ImmutableSortedSet`1":
                    return Collection.ComparedBy("KeyComparer");
                case "System.Collections.Immutable.ImmutableDictionary`2":
                case "System.Collections.Immutable.ImmutableSortedDictionary`2":
                    return Collection.ComparedBy("KeyComparer", "ValueComparer");
                default:
                    return null;
            }
        }

        // A comparer is named only when it is one the framework hands out and is known by the
        // instance: the four fixed StringComparers, and the default for the type. Any other might
        // compare in a way only it knows, so the collection that uses it has no fingerprint.
        private static string? ComparerText(object? comparer)
        {
            if (comparer is null) return "n";
            if (ReferenceEquals(comparer, StringComparer.Ordinal)) return "o";
            if (ReferenceEquals(comparer, StringComparer.OrdinalIgnoreCase)) return "oi";
            if (ReferenceEquals(comparer, StringComparer.InvariantCulture)) return "i";
            if (ReferenceEquals(comparer, StringComparer.InvariantCultureIgnoreCase)) return "ii";

            return ReferenceEquals(comparer, DefaultComparers.GetOrAdd(comparer.GetType(), DefaultOf)) ? "d" : null;
        }

        // EqualityComparer<T>.Default or Comparer<T>.Default, for the T this comparer type compares.
        private static object? DefaultOf(Type comparerType)
        {
            for (var t = comparerType.BaseType; t != null; t = t.BaseType)
            {
                if (!t.IsGenericType) continue;

                var definition = t.GetGenericTypeDefinition();
                if (definition == typeof(EqualityComparer<>) || definition == typeof(Comparer<>))
                {
                    return t.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                }
            }

            return null;
        }

        // A field is shown when a described member returns it: the field itself if public, or the
        // public getter of the auto-property (or anonymous type property) the compiler made it
        // for. A getter written by hand over a private field might return anything.
        //
        // The field's name is not enough. With the field keyword a getter written by hand sits
        // over a field named like an auto-property's, and "get => field > 0 ? 1 : 0" returned 1
        // for 5 and for 7, so two values a record's own equality tells apart had one fingerprint.
        // The compiler marks the getters it writes itself, and marks an anonymous type as a whole.
        private static bool IsShown(FieldInfo field, Type declaringType, MemberInfo[] members)
        {
            var name = field.Name;
            var property = false;
            var anonymous = false;

            if (!field.IsPublic)
            {
                var end = name.IndexOf('>');
                if (end < 2 || name[0] != '<') return false;

                var suffix = name.Substring(end + 1);
                anonymous = suffix == "i__Field";
                if (!anonymous && suffix != "k__BackingField") return false;

                name = name.Substring(1, end - 1);
                property = true;
            }

            foreach (var member in members)
            {
                if (member is PropertyInfo == property && member.DeclaringType == declaringType
                    && string.Equals(member.Name, name, StringComparison.Ordinal))
                {
                    if (!(member is PropertyInfo shown)) return true;

                    MemberInfo written = anonymous ? declaringType : shown.GetMethod!;
                    return written.IsDefined(typeof(CompilerGeneratedAttribute), false);
                }
            }

            return false;
        }

        private sealed class Writer
        {
            private readonly StringBuilder _sb = new StringBuilder();
            private readonly Dictionary<Type, int> _types = new Dictionary<Type, int>();
            private readonly Dictionary<object, int> _seen = new Dictionary<object, int>(ByReference.Instance);
            private int _nodes;

            public override string ToString() => _sb.ToString();

            public void Text(string s) => _sb.Append(s.Length).Append(':').Append(s);

            private void TypeTag(Type type)
            {
                if (_types.TryGetValue(type, out var id))
                {
                    _sb.Append('T').Append(id).Append(';');
                    return;
                }

                _types[type] = _types.Count;
                _sb.Append('D');
                Text(type.AssemblyQualifiedName ?? type.FullName ?? type.Name);
            }

            public bool Value(object? value, int depth)
            {
                if (value is null)
                {
                    _sb.Append('n');
                    return true;
                }

                if (depth > MaxDepth || ++_nodes > MaxNodes) return false;

                var type = value.GetType();
                TypeTag(type);

                if (IsLeaf(type))
                {
                    _sb.Append('v');
                    Text(LeafText(value));
                    return true;
                }

                if (value is Type t)
                {
                    _sb.Append('v');
                    Text(t.AssemblyQualifiedName ?? t.FullName ?? t.Name);
                    return true;
                }

                if (value is Delegate || value is MemberInfo || value is Pointer) return false;

                var shape = ShapeOf(type);
                if (ReferenceEquals(shape, Shape.Opaque)) return false;

                if (ReferenceEquals(shape, Shape.ExactText) || ReferenceEquals(shape, Shape.RoundTripText))
                {
                    _sb.Append('v');
                    try
                    {
                        Text(ReferenceEquals(shape, Shape.ExactText)
                            ? LeafText(value)
                            : ((IFormattable)value).ToString("O", CultureInfo.InvariantCulture));
                    }
                    catch (Exception)
                    {
                        return false;
                    }

                    return true;
                }

                if (!type.IsValueType)
                {
                    if (_seen.TryGetValue(value, out var id))
                    {
                        _sb.Append('r').Append(id).Append(';');
                        return true;
                    }

                    _seen[value] = _seen.Count;
                }

                if (shape.Wraps != null)
                {
                    _sb.Append('w');
                    return TryRead(shape.Wraps, value, out var wrapped)
                        && Value(wrapped, depth + 1)
                        && Members(value, shape.Members, depth);
                }

                if (shape.Items)
                {
                    foreach (var property in shape.Comparers)
                    {
                        if (!TryRead(property, value, out var comparer) || !(ComparerText(comparer) is { } text)) return false;

                        _sb.Append('c').Append(text).Append(';');
                    }

                    _sb.Append('[');
                    try
                    {
                        foreach (var item in (IEnumerable)value)
                        {
                            if (!Value(item, depth + 1)) return false;
                        }
                    }
                    catch (Exception)
                    {
                        return false;
                    }

                    _sb.Append(']');
                    return Members(value, shape.Members, depth);
                }

                return shape.Members.Length > 0 && Members(value, shape.Members, depth);
            }

            private static bool TryRead(MemberInfo member, object value, out object? result)
            {
                try
                {
                    result = member is PropertyInfo p ? p.GetValue(value) : ((FieldInfo)member).GetValue(value);
                    return true;
                }
                catch (Exception)
                {
                    result = null;
                    return false;
                }
            }

            private bool Members(object value, MemberInfo[] members, int depth)
            {
                _sb.Append('{');
                foreach (var member in members)
                {
                    if (!TryRead(member, value, out var memberValue)) return false;

                    _sb.Append(member is PropertyInfo ? 'p' : 'f');
                    Text(member.Name);
                    if (!Value(memberValue, depth + 1)) return false;
                }

                _sb.Append('}');
                return true;
            }
        }

        private sealed class ByReference : IEqualityComparer<object>
        {
            public static readonly ByReference Instance = new ByReference();

            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
