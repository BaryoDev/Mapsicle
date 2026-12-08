using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    /// </remarks>
    internal static class Fingerprint
    {
        private const int MaxDepth = 64;
        private const int MaxNodes = 100_000;

        private const string InlineArray = "System.Runtime.CompilerServices.InlineArrayAttribute";

        private static readonly ConcurrentDictionary<Type, Shape> Shapes = new ConcurrentDictionary<Type, Shape>();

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

        public static string Hash(string fingerprint)
        {
            var bytes = Encoding.UTF8.GetBytes(fingerprint);
#if NET5_0_OR_GREATER
            var hash = SHA256.HashData(bytes);
#else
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

        private static string LeafText(object value) => value switch
        {
            double d => d.ToString("R", CultureInfo.InvariantCulture),
            float f => f.ToString("R", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToString("O", CultureInfo.InvariantCulture),
            Enum e => e.ToString("D"),
            Uri u => UriText(u),
#if NET7_0_OR_GREATER
            DateOnly d => d.ToString("O", CultureInfo.InvariantCulture),
            TimeOnly t => t.ToString("O", CultureInfo.InvariantCulture),
#endif
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };

        private static string UriText(Uri uri)
        {
            var original = uri.OriginalString;
            return original.Length.ToString(CultureInfo.InvariantCulture) + ":" + original
                + (uri.UserEscaped ? "e" : "c")
                + (uri.IsAbsoluteUri ? "a" + uri.AbsoluteUri : "r");
        }

        /// <summary>
        /// How one runtime type is described. Worked out once per type: the reflection here must
        /// never run per call.
        /// </summary>
        private sealed class Shape
        {
            public static readonly Shape Opaque = new Shape(Array.Empty<MemberInfo>());
            public static readonly Shape ExactText = new Shape(Array.Empty<MemberInfo>());

            public Shape(MemberInfo[] members) => Members = members;

            public MemberInfo[] Members { get; }
        }

        private static Shape ShapeOf(Type type) => Shapes.GetOrAdd(type, Describe);

        private static Shape Describe(Type type)
        {
            if (HasExactText(type)) return Shape.ExactText;
            if (type.IsArray && !IsItsItems(type)) return Shape.Opaque;

            // A collection the framework owns is its items, and what it adds to them (Capacity,
            // Comparer, SyncRoot) is not mapped. A user type built on one is checked from itself
            // up to that base, since members it adds might be mapped.
            Type? collection = null;
            if (typeof(IEnumerable).IsAssignableFrom(type))
            {
                for (var t = type; t != null && collection is null; t = t.BaseType)
                {
                    if (IsItsItems(t) && typeof(IEnumerable).IsAssignableFrom(t)) collection = t;
                }
            }

            var members = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0)
                .Cast<MemberInfo>()
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                .Where(m => collection is null || m.DeclaringType?.IsAssignableFrom(collection) != true)
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ToArray();

            if (IsItsProperties(type)) return new Shape(members);

            const BindingFlags declared =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            for (var t = type; t != null && t != collection; t = t.BaseType)
            {
                // Storage the fields do not account for: a declared size, a fixed buffer or an
                // inline array, which reflection shows as its first element only.
                if (t.StructLayoutAttribute is { Size: > 0 }) return Shape.Opaque;
                if (t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == InlineArray)) return Shape.Opaque;

                foreach (var field in t.GetFields(declared))
                {
                    if (!IsShown(field, t, members)) return Shape.Opaque;
                }
            }

            return new Shape(members);
        }

        // Framework values whose LeafText is their whole value. A subclass is not on the list,
        // except the ones the framework itself hands out for IPAddress.Loopback and the like.
        private static bool HasExactText(Type type) =>
            type == typeof(BigInteger) || type == typeof(Version) || type == typeof(Uri)
            || (typeof(IPAddress).IsAssignableFrom(type) && type.Assembly == typeof(IPAddress).Assembly)
#if NET7_0_OR_GREATER
            || type == typeof(Half) || type == typeof(Int128) || type == typeof(UInt128)
            || type == typeof(DateOnly) || type == typeof(TimeOnly)
#endif
            ;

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

        // Not every framework type that enumerates is its items: a NameValueCollection yields keys
        // and no values, an XmlNode yields children and no attributes, a grouping hides its key.
        // An array of more than one dimension, or one that does not start at zero, has a shape its
        // items do not show.
        private static bool IsItsItems(Type type)
        {
            if (type.IsArray) return type.GetArrayRank() == 1 && type.Name.EndsWith("[]", StringComparison.Ordinal);

            switch (type.Namespace)
            {
                case "System.Collections":
                case "System.Collections.Generic":
                case "System.Collections.ObjectModel":
                case "System.Collections.Concurrent":
                case "System.Collections.Immutable":
                case "System.Collections.Frozen":
                    return true;
                default:
                    return false;
            }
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

                if (ReferenceEquals(shape, Shape.ExactText))
                {
                    _sb.Append('v');
                    try
                    {
                        Text(LeafText(value));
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

                if (value is IEnumerable items)
                {
                    _sb.Append('[');
                    try
                    {
                        foreach (var item in items)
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

            private bool Members(object value, MemberInfo[] members, int depth)
            {
                _sb.Append('{');
                foreach (var member in members)
                {
                    object? memberValue;
                    try
                    {
                        memberValue = member is PropertyInfo p ? p.GetValue(value) : ((FieldInfo)member).GetValue(value);
                    }
                    catch (Exception)
                    {
                        return false;
                    }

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
