using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Mapsicle.Fluent;

namespace Mapsicle.Json
{
    /// <summary>
    /// Extension methods for JSON serialization integration with Mapsicle mappings.
    /// </summary>
    public static class JsonMappingExtensions
    {
        private static readonly Lazy<JsonSerializerOptions> _lazyDefaultOptions = new(CreateDefaultOptions);
        private static volatile JsonSerializerOptions? _overriddenOptions;

        /// <summary>
        /// Gets or sets the default JSON serializer options used when none are specified.
        /// </summary>
        public static JsonSerializerOptions DefaultOptions
        {
            get => _overriddenOptions ?? _lazyDefaultOptions.Value;
            set => _overriddenOptions = value;
        }

        private static JsonSerializerOptions CreateDefaultOptions()
        {
            return new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                WriteIndented = false
            };
        }

        #region MapToJson - Object to JSON

        /// <summary>
        /// Maps the source object to the destination type and serializes to JSON string.
        /// </summary>
        /// <typeparam name="TDest">The destination type to map to.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>JSON string representation of the mapped object.</returns>
        public static string? MapToJson<TDest>(this object? source, JsonSerializerOptions? options = null)
        {
            if (source is null) return null;

            var mapped = source.MapTo<TDest>();
            if (mapped is null) return null;

            return JsonSerializer.Serialize(mapped, options ?? DefaultOptions);
        }

        /// <summary>
        /// Maps the source object to the destination type and serializes to JSON string using IMapper.
        /// </summary>
        /// <typeparam name="TDest">The destination type to map to.</typeparam>
        /// <param name="mapper">The mapper instance.</param>
        /// <param name="source">The source object.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>JSON string representation of the mapped object.</returns>
        public static string? MapToJson<TDest>(this IMapper mapper, object? source, JsonSerializerOptions? options = null)
        {
            if (source is null) return null;

            var mapped = mapper.Map<TDest>(source);
            if (mapped is null) return null;

            return JsonSerializer.Serialize(mapped, options ?? DefaultOptions);
        }

        /// <summary>
        /// Maps the source object to the destination type and serializes to a UTF-8 byte array.
        /// </summary>
        /// <typeparam name="TDest">The destination type to map to.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>UTF-8 encoded JSON bytes.</returns>
        public static byte[]? MapToJsonBytes<TDest>(this object? source, JsonSerializerOptions? options = null)
        {
            if (source is null) return null;

            var mapped = source.MapTo<TDest>();
            if (mapped is null) return null;

            return JsonSerializer.SerializeToUtf8Bytes(mapped, options ?? DefaultOptions);
        }

        /// <summary>
        /// Maps the source object to the destination type and writes to a stream asynchronously.
        /// </summary>
        /// <typeparam name="TDest">The destination type to map to.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="stream">The stream to write to.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        public static async Task MapToJsonAsync<TDest>(
            this object? source,
            Stream stream,
            JsonSerializerOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            if (source is null) return;

            var mapped = source.MapTo<TDest>();
            if (mapped is null) return;

            // The stream outlives the call: a partial map inside a larger call over the limit on
            // objects per call is not written to it.
            Mapper.ThrowIfLimitHit();
            await JsonSerializer.SerializeAsync(stream, mapped, options ?? DefaultOptions, cancellationToken);
        }

        #endregion

        #region MapFromJson - JSON to Object

        /// <summary>
        /// Deserializes JSON and maps to the destination type.
        /// </summary>
        /// <typeparam name="TIntermediate">The intermediate type to deserialize to.</typeparam>
        /// <typeparam name="TDest">The final destination type to map to.</typeparam>
        /// <param name="json">The JSON string.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>The mapped destination object.</returns>
        public static TDest? MapFromJson<TIntermediate, TDest>(
            this string? json,
            JsonSerializerOptions? options = null)
        {
            // Explicit null check (not IsNullOrEmpty) so the netstandard2.0 compiler can narrow json to non-null
            if (json is null || json.Length == 0) return default;

            var intermediate = JsonSerializer.Deserialize<TIntermediate>(json, options ?? DefaultOptions);
            if (intermediate is null) return default;

            return intermediate.MapTo<TDest>();
        }

        /// <summary>
        /// Deserializes JSON and maps to the destination type using IMapper.
        /// </summary>
        /// <typeparam name="TIntermediate">The intermediate type to deserialize to.</typeparam>
        /// <typeparam name="TDest">The final destination type to map to.</typeparam>
        /// <param name="mapper">The mapper instance.</param>
        /// <param name="json">The JSON string.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>The mapped destination object.</returns>
        public static TDest? MapFromJson<TIntermediate, TDest>(
            this IMapper mapper,
            string? json,
            JsonSerializerOptions? options = null)
        {
            // Explicit null check (not IsNullOrEmpty) so the netstandard2.0 compiler can narrow json to non-null
            if (json is null || json.Length == 0) return default;

            var intermediate = JsonSerializer.Deserialize<TIntermediate>(json, options ?? DefaultOptions);
            if (intermediate is null) return default;

            return mapper.Map<TIntermediate, TDest>(intermediate);
        }

        /// <summary>
        /// Deserializes JSON from a stream and maps to the destination type asynchronously.
        /// </summary>
        /// <typeparam name="TIntermediate">The intermediate type to deserialize to.</typeparam>
        /// <typeparam name="TDest">The final destination type to map to.</typeparam>
        /// <param name="stream">The stream containing JSON.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The mapped destination object.</returns>
        public static async Task<TDest?> MapFromJsonAsync<TIntermediate, TDest>(
            this Stream stream,
            JsonSerializerOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var intermediate = await JsonSerializer.DeserializeAsync<TIntermediate>(
                stream, options ?? DefaultOptions, cancellationToken);

            if (intermediate is null) return default;

            return intermediate.MapTo<TDest>();
        }

        /// <summary>
        /// Deserializes JSON from UTF-8 bytes and maps to the destination type.
        /// </summary>
        /// <typeparam name="TIntermediate">The intermediate type to deserialize to.</typeparam>
        /// <typeparam name="TDest">The final destination type to map to.</typeparam>
        /// <param name="utf8Json">The UTF-8 encoded JSON bytes.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>The mapped destination object.</returns>
        public static TDest? MapFromJsonBytes<TIntermediate, TDest>(
            this ReadOnlySpan<byte> utf8Json,
            JsonSerializerOptions? options = null)
        {
            if (utf8Json.IsEmpty) return default;

            var intermediate = JsonSerializer.Deserialize<TIntermediate>(utf8Json, options ?? DefaultOptions);
            if (intermediate is null) return default;

            return intermediate.MapTo<TDest>();
        }

        #endregion

        #region Collection Mapping

        /// <summary>
        /// Maps a collection of objects to JSON array string.
        /// </summary>
        /// <typeparam name="TDest">The destination type for each item.</typeparam>
        /// <param name="source">The source collection.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>
        /// JSON array string with one element per source element. A null element stays null, or
        /// becomes <c>default</c> when <typeparamref name="TDest"/> is a non-nullable value type.
        /// </returns>
        public static string? MapCollectionToJson<TDest>(
            this IEnumerable<object>? source,
            JsonSerializerOptions? options = null)
        {
            if (source is null) return null;

            // Null elements are kept as null so positions line up with the source; dropping them
            // shifted every later element and broke callers that zip the output with the input.
            var mapped = new List<TDest>();
            // One call for the limit on objects per call: the items share one count.
            var held = Mapper.HoldCall();
            try
            {
                foreach (var item in source)
                {
                    var mark = Mapper.ChargeMark;
                    mapped.Add(item is null ? default! : item.MapTo<TDest>()!);
                    Mapper.ChargeUnbuilt(mark);
                }
            }
            finally
            {
                if (held) Mapper.ReleaseCall();
            }

            return JsonSerializer.Serialize(mapped, options ?? DefaultOptions);
        }

        /// <summary>
        /// Deserializes JSON array and maps each item to the destination type.
        /// </summary>
        /// <typeparam name="TIntermediate">The intermediate type to deserialize to.</typeparam>
        /// <typeparam name="TDest">The final destination type to map to.</typeparam>
        /// <param name="json">The JSON array string.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>
        /// List of mapped destination objects, one per array element. A null element stays null, or
        /// becomes <c>default</c> when <typeparamref name="TDest"/> is a non-nullable value type.
        /// </returns>
        public static List<TDest> MapCollectionFromJson<TIntermediate, TDest>(
            this string? json,
            JsonSerializerOptions? options = null)
        {
            // Explicit null check (not IsNullOrEmpty) so the netstandard2.0 compiler can narrow json to non-null
            if (json is null || json.Length == 0) return new List<TDest>();

            var intermediates = JsonSerializer.Deserialize<List<TIntermediate>>(json, options ?? DefaultOptions);
            if (intermediates is null) return new List<TDest>();

            var result = new List<TDest>(intermediates.Count);
            // One call for the limit on objects per call: the items share one count.
            var held = Mapper.HoldCall();
            try
            {
                foreach (var item in intermediates)
                {
                    var mark = Mapper.ChargeMark;
                    result.Add(item is null ? default! : item.MapTo<TDest>()!);
                    Mapper.ChargeUnbuilt(mark);
                }
            }
            finally
            {
                if (held) Mapper.ReleaseCall();
            }

            return result;
        }

        #endregion

        #region JsonDocument Mapping

        /// <summary>
        /// Maps properties from a JsonDocument to a destination type.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="document">The JSON document.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>The mapped destination object.</returns>
        public static TDest? MapFromJsonDocument<TDest>(
            this JsonDocument? document,
            JsonSerializerOptions? options = null)
            where TDest : new()
        {
            if (document is null) return default;

            return JsonSerializer.Deserialize<TDest>(document.RootElement.GetRawText(), HonouringIgnoreMap(options ?? DefaultOptions));
        }

        /// <summary>
        /// Maps properties from a JsonElement to a destination type.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="element">The JSON element.</param>
        /// <param name="options">Optional JSON serializer options.</param>
        /// <returns>The mapped destination object.</returns>
        public static TDest? MapFromJsonElement<TDest>(
            this JsonElement element,
            JsonSerializerOptions? options = null)
            where TDest : new()
        {
            return JsonSerializer.Deserialize<TDest>(element.GetRawText(), HonouringIgnoreMap(options ?? DefaultOptions));
        }

        // These two deserialize straight into TDest without going through the mapper, so the
        // serializer wrote every matching member and {"isAdmin":true} set an [IgnoreMap] IsAdmin.
        // A copy of the caller's options with a resolver modifier that closes every way the
        // serializer has of writing an [IgnoreMap] property, at every depth, is built once per
        // options instance.
        //
        // There are three ways, and each was open at some point:
        //   the setter, which is removed;
        //   the getter, when the options or an attribute ask the serializer to populate what a
        //   get-only member already holds, so the member is told to replace instead;
        //   a constructor parameter, as in record Owner(string Name, [property: IgnoreMap] bool
        //   IsAdmin). The serializer reads a constructor argument with the converter of the
        //   matching property, so the property gets a converter that skips the value and hands
        //   back what the constructor would get with the argument left out.
        private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonSerializerOptions> _ignoreMapOptions = new();

        private static JsonSerializerOptions HonouringIgnoreMap(JsonSerializerOptions options) =>
            _ignoreMapOptions.GetValue(options, static source =>
            {
                var copy = new JsonSerializerOptions(source);
                copy.TypeInfoResolver = (source.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver())
                    .WithAddedModifier(SkipIgnoreMapMembers);
                return copy;
            });

        private static void SkipIgnoreMapMembers(JsonTypeInfo typeInfo)
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object) return;

            Dictionary<string, MemberInfo>? byJsonName = null;

            foreach (var property in typeInfo.Properties)
            {
                // A context generated by System.Text.Json 8 names no member for its properties,
                // so asking only AttributeProvider found nothing to act on and every [IgnoreMap]
                // member of such a context was written from the payload.
                if (property.AttributeProvider is not MemberInfo member)
                {
                    if (WritesNothing(typeInfo, property)) continue;

                    byJsonName ??= MembersByJsonName(typeInfo.Type, typeInfo.Options);

                    if (!byJsonName.TryGetValue(property.Name, out member!) || IsListedOnly(member, property))
                    {
                        throw new InvalidOperationException(
                            $"Mapsicle.Json cannot tell whether the JSON property '{property.Name}' of {typeInfo.Type} " +
                            "writes an [IgnoreMap] member: the serializer contract names no member for it and none " +
                            "of the members the serializer reads has that JSON name. Deserialize this type with " +
                            "JsonSerializer directly, or keep its properties and fields from being trimmed.");
                    }
                }

                // Attribute.IsDefined rather than member.IsDefined: on a PropertyInfo the second one
                // ignores inherit, so an [IgnoreMap] on a virtual property was lost when the
                // destination overrode it and the payload set the member.
                if (!Attribute.IsDefined(member, typeof(IgnoreMapAttribute), inherit: true)) continue;

                property.Set = null;
                property.ObjectCreationHandling = JsonObjectCreationHandling.Replace;

                // The serializer accepts [JsonNumberHandling] on a collection only while the
                // collection keeps its built-in converter. Left on, an ignored List<int> carrying
                // the attribute made every call for its type throw InvalidOperationException.
                property.NumberHandling = null;

                // On every ignored property, not only one a constructor is seen to take: whether
                // the value is skipped must not rest on the constructor still being there to read.
                property.CustomConverter = new OmittedValueConverter(
                    OmittedValue(typeInfo.Type, member.Name, property.PropertyType));
            }
        }

        /// <summary>
        /// Whether a contract property that names no member is one the serializer cannot write
        /// through, so that which member it stands for does not matter.
        /// </summary>
        /// <remarks>
        /// The serializer writes through a setter, through a constructor parameter, and through
        /// the getter when it populates. A type with CreateObject set is not built through a
        /// constructor with parameters, and extension data is collected only by a member that has
        /// a setter. Asking for the member of a property that could write nothing threw for a
        /// type with no <c>[IgnoreMap]</c> at all: a <c>[JsonIgnore]</c> property a trimmed app no
        /// longer holds, or a property a caller's modifier adds to be written out only. Under
        /// options that prefer to populate, the same was still asked of a getter-only string or
        /// value type, which the serializer never populates: a string has nothing to add to and
        /// a value type needs a setter to be put back.
        /// </remarks>
        private static bool WritesNothing(JsonTypeInfo typeInfo, JsonPropertyInfo property)
        {
            if (property.Set is not null || typeInfo.CreateObject is null) return false;
            if (property.Get is null) return true;
            if (property.PropertyType == typeof(string) || property.PropertyType.IsValueType) return true;

            var handling = property.ObjectCreationHandling
                ?? typeInfo.PreferredPropertyObjectCreationHandling
                ?? typeInfo.Options.PreferredObjectCreationHandling;

            return handling != JsonObjectCreationHandling.Populate;
        }

        /// <summary>
        /// Whether a name was matched only to a <c>[JsonIgnore]</c> member while the contract
        /// property has something to call.
        /// </summary>
        /// <remarks>
        /// The serializer lists a <c>[JsonIgnore]</c> member with no getter and no setter. A
        /// property that carries that member's JSON name and can still be called is some other
        /// member under a new name. Taken for the <c>[JsonIgnore]</c> member, a contract whose
        /// modifier renamed an <c>[IgnoreMap]</c> property that way kept its setter.
        /// </remarks>
        private static bool IsListedOnly(MemberInfo member, JsonPropertyInfo property) =>
            (property.Get is not null || property.Set is not null)
            && member.GetCustomAttribute<JsonIgnoreAttribute>(inherit: false)?.Condition == JsonIgnoreCondition.Always;

        /// <summary>
        /// The properties and fields of a type under the names the serializer gives them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Only a member the serializer puts in its contract takes part, by the rules of
        /// DefaultJsonTypeInfoResolver in System.Text.Json 8.0 and 10.0: a property with a public
        /// getter or setter or <c>[JsonInclude]</c>, a field with <c>[JsonInclude]</c> or a public
        /// one under IncludeFields. Its name is <c>[JsonPropertyName]</c> on that declaration,
        /// otherwise the naming policy, otherwise its own name. A member the serializer leaves
        /// out took part before, so a private <c>new</c> property stood in for the
        /// <c>[IgnoreMap]</c> property it hides and the payload filled that one.
        /// </para>
        /// <para>
        /// The serializer keeps one of two members that share a JSON name, and which one is not
        /// worked out here. If either is marked <c>[IgnoreMap]</c> the name is skipped. A
        /// <c>[JsonIgnore]</c> member is listed in the contract with nothing to call, and stands
        /// for a name only when no member the serializer uses has it.
        /// </para>
        /// </remarks>
#if !NETSTANDARD2_0
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "A member the trimmer removed is not found here, and a JSON property that matches no member makes the caller throw instead of deserializing unchecked.")]
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075",
            Justification = "A member the trimmer removed is not found here, and a JSON property that matches no member makes the caller throw instead of deserializing unchecked.")]
#endif
        private static Dictionary<string, MemberInfo> MembersByJsonName(Type type, JsonSerializerOptions options)
        {
            const BindingFlags declared =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            var levels = new List<Type>();
            for (var level = type; level != null && level != typeof(object); level = level.BaseType) levels.Add(level);
            if (type.IsInterface) levels.AddRange(type.GetInterfaces());

            var used = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);
            var listedOnly = new Dictionary<string, MemberInfo>(StringComparer.Ordinal);

            foreach (var level in levels)
            {
                foreach (var candidate in level.GetProperties(declared))
                {
                    if (candidate.GetIndexParameters().Length > 0) continue;

                    if (candidate.GetMethod?.IsPublic == true
                        || candidate.SetMethod?.IsPublic == true
                        || candidate.IsDefined(typeof(JsonIncludeAttribute), inherit: false))
                    {
                        AddByJsonName(candidate, options, used, listedOnly);
                    }
                }

                foreach (var candidate in level.GetFields(declared))
                {
                    if (candidate.IsDefined(typeof(JsonIncludeAttribute), inherit: false)
                        || (candidate.IsPublic && options.IncludeFields))
                    {
                        AddByJsonName(candidate, options, used, listedOnly);
                    }
                }
            }

            foreach (var listed in listedOnly)
            {
                if (!used.ContainsKey(listed.Key)) used.Add(listed.Key, listed.Value);
            }

            return used;
        }

        private static void AddByJsonName(
            MemberInfo member,
            JsonSerializerOptions options,
            Dictionary<string, MemberInfo> used,
            Dictionary<string, MemberInfo> listedOnly)
        {
            // Not inherited: the serializer gives an override its own name, so reading the base
            // declaration's [JsonPropertyName] here left the override's property unmatched.
            var name = member.GetCustomAttribute<JsonPropertyNameAttribute>(inherit: false)?.Name
                ?? options.PropertyNamingPolicy?.ConvertName(member.Name)
                ?? member.Name;

            var into = member.GetCustomAttribute<JsonIgnoreAttribute>(inherit: false)?.Condition == JsonIgnoreCondition.Always
                ? listedOnly
                : used;

            if (!into.TryGetValue(name, out var existing)
                || (!Attribute.IsDefined(existing, typeof(IgnoreMapAttribute), inherit: true)
                    && Attribute.IsDefined(member, typeof(IgnoreMapAttribute), inherit: true)))
            {
                into[name] = member;
            }
        }

        /// <summary>
        /// What an ignored member holds when the payload is not allowed to fill it: the default
        /// its constructor parameter declares, otherwise the default of its type.
        /// </summary>
#if !NETSTANDARD2_0
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067",
            Justification = "Only a value type is created, and a value type with no constructor to call is zeroed.")]
#endif
        private static object? OmittedValue(Type declaringType, string memberName, Type propertyType)
        {
            if (DeserializationConstructor(declaringType) is { } constructor)
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    if (parameter.ParameterType == propertyType
                        && string.Equals(parameter.Name, memberName, StringComparison.OrdinalIgnoreCase)
                        && DeclaredDefault(parameter) is { } declaredDefault)
                    {
                        return declaredDefault;
                    }
                }
            }

            // The converter hands the value back boxed, and null cannot be unboxed into a bool.
            // Not Activator.CreateInstance, which runs a parameterless constructor a struct
            // declares. An ignored struct argument then held what that constructor set when the
            // payload sent the key and zero when it did not, and a constructor that throws failed
            // every call for the type.
            return propertyType.IsValueType && Nullable.GetUnderlyingType(propertyType) is null
#if NETSTANDARD2_0
                ? System.Runtime.Serialization.FormatterServices.GetUninitializedObject(propertyType)
#else
                ? RuntimeHelpers.GetUninitializedObject(propertyType)
#endif
                : null;
        }

        /// <summary>
        /// The constructor System.Text.Json builds the type with when it binds parameters: the one
        /// marked <c>[JsonConstructor]</c>, otherwise the only public one of a class.
        /// </summary>
#if !NETSTANDARD2_0
        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070",
            Justification = "The constructor only decides between the default a parameter declares and the default of its type. Trimmed away, the member gets the default of its type; the payload value is skipped either way.")]
#endif
        private static ConstructorInfo? DeserializationConstructor(Type type)
        {
            const BindingFlags anyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            foreach (var constructor in type.GetConstructors(anyInstance))
            {
                if (constructor.IsDefined(typeof(JsonConstructorAttribute), inherit: false)) return constructor;
            }

            if (type.IsValueType) return null;

            var visible = type.GetConstructors();
            return visible.Length == 1 ? visible[0] : null;
        }

        private static object? DeclaredDefault(ParameterInfo parameter)
        {
            if (!parameter.HasDefaultValue) return null;

            var value = parameter.DefaultValue;
            if (value is null) return null;

            var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
            if (type.IsEnum && !type.IsInstanceOfType(value)) value = Enum.ToObject(type, value);

            return type.IsInstanceOfType(value) ? value : null;
        }

        /// <summary>
        /// Reads past whatever the payload sent for an ignored member and returns the value the
        /// member has when nothing is sent.
        /// </summary>
        /// <remarks>
        /// One converter for every member type, holding the value boxed. A converter closed over
        /// the member's type had to be built with MakeGenericType, which NativeAOT cannot do for
        /// a bool or an int, so every record with such a member threw there.
        /// </remarks>
        private sealed class OmittedValueConverter : JsonConverter<object?>
        {
            private readonly object? _omitted;

            public OmittedValueConverter(object? omitted) => _omitted = omitted;

            public override bool HandleNull => true;

            public override bool CanConvert(Type typeToConvert) => true;

            public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                reader.Skip();
                return _omitted;
            }

            public override void Write(Utf8JsonWriter writer, object? value, JsonSerializerOptions options)
            {
                if (value is null) writer.WriteNullValue();
                else JsonSerializer.Serialize(writer, value, options.GetTypeInfo(value.GetType()));
            }
        }

        #endregion
    }

    /// <summary>
    /// JSON serializer options presets for common scenarios.
    /// </summary>
    public static class JsonMappingOptions
    {
        /// <summary>
        /// Camel case property names with null value exclusion.
        /// </summary>
        public static JsonSerializerOptions CamelCase { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Snake case property names (e.g., user_name).
        /// </summary>
        public static JsonSerializerOptions SnakeCase { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Kebab case property names (e.g., user-name).
        /// </summary>
        public static JsonSerializerOptions KebabCase { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.KebabCaseLower,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Indented output for human readability.
        /// </summary>
        public static JsonSerializerOptions Indented { get; } = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        /// <summary>
        /// Strict mode - case sensitive, no extra properties allowed.
        /// </summary>
        public static JsonSerializerOptions Strict { get; } = new()
        {
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
    }
}
