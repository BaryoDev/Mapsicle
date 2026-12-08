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
            foreach (var item in source)
            {
                mapped.Add(item is null ? default! : item.MapTo<TDest>()!);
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
            foreach (var item in intermediates)
            {
                result.Add(item is null ? default! : item.MapTo<TDest>()!);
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
        // A copy of the caller's options with a resolver modifier that removes the setter of every
        // [IgnoreMap] property, at every depth, is built once per options instance.
        //
        // Removing the setter was not enough for a member the serializer binds through a
        // constructor parameter: record Owner(string Name, [property: IgnoreMap] bool IsAdmin)
        // still received isAdmin from the payload. The serializer reads a constructor argument
        // with the converter of the matching property, so that property also gets a converter
        // that skips the value and hands back what the constructor would get with the argument
        // left out.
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

            foreach (var property in typeInfo.Properties)
            {
                // Attribute.IsDefined rather than member.IsDefined: on a PropertyInfo the second one
                // ignores inherit, so an [IgnoreMap] on a virtual property was lost when the
                // destination overrode it and the payload set the member.
                if (property.AttributeProvider is MemberInfo member
                    && Attribute.IsDefined(member, typeof(IgnoreMapAttribute), inherit: true))
                {
                    property.Set = null;

                    if (ConverterForConstructorBound(typeInfo.Type, member.Name, property.PropertyType) is { } skip)
                    {
                        property.CustomConverter = skip;
                    }
                }
            }
        }

        /// <summary>
        /// The converter for an ignored member that a constructor takes as a parameter, or null when
        /// no constructor of the type has a parameter of that name.
        /// </summary>
        /// <remarks>
        /// Any constructor, not only the one the serializer will choose, so the control does not
        /// rest on this file choosing the same one. The chosen constructor only decides which
        /// declared default the member is given.
        /// </remarks>
        private static JsonConverter? ConverterForConstructorBound(Type declaringType, string memberName, Type propertyType)
        {
            const BindingFlags anyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

            var chosen = DeserializationConstructor(declaringType);
            var bound = false;
            object? omitted = null;

            foreach (var constructor in declaringType.GetConstructors(anyInstance))
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    if (!string.Equals(parameter.Name, memberName, StringComparison.OrdinalIgnoreCase)) continue;

                    bound = true;

                    if (constructor == chosen && parameter.ParameterType == propertyType)
                    {
                        omitted = DeclaredDefault(parameter);
                    }
                }
            }

            if (!bound) return null;

            return (JsonConverter)Activator.CreateInstance(
                typeof(OmittedValueConverter<>).MakeGenericType(propertyType), omitted)!;
        }

        /// <summary>
        /// The constructor System.Text.Json builds the type with when it binds parameters: the one
        /// marked <c>[JsonConstructor]</c>, otherwise the only public one of a class.
        /// </summary>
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
        private sealed class OmittedValueConverter<T> : JsonConverter<T>
        {
            private readonly T _omitted;

            public OmittedValueConverter(object? omitted) => _omitted = omitted is null ? default! : (T)omitted;

            public override bool HandleNull => true;

            public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                reader.Skip();
                return _omitted;
            }

            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
                JsonSerializer.Serialize(writer, value, options);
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
