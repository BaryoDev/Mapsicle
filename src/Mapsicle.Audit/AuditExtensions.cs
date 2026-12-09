using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mapsicle.Fluent;

namespace Mapsicle.Audit
{
    /// <summary>
    /// Extension methods for auditing and change tracking during mapping operations.
    /// </summary>
    public static class AuditExtensions
    {
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

        private static PropertyInfo[] GetCachedProperties(Type type)
        {
            // CanRead is true for a private getter and for an indexer, so Diff read values the type
            // did not expose and threw TargetParameterCountException on any type with an indexer.
            return _propertyCache.GetOrAdd(type, t =>
                t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetGetMethod() != null && p.GetIndexParameters().Length == 0)
                    .ToArray());
        }

        #region MapWithAudit

        /// <summary>
        /// Maps the source object to the destination type and returns an audit trail of the mapping.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <returns>An audited mapping result containing the mapped object and change details.</returns>
        public static AuditedMappingResult<TDest> MapWithAudit<TDest>(this object? source)
            where TDest : new()
        {
            if (source is null)
            {
                return new AuditedMappingResult<TDest>(default, new MappingAudit
                {
                    SourceType = null,
                    DestinationType = typeof(TDest),
                    MappedAt = DateTime.UtcNow,
                    WasSuccessful = false,
                    FailureReason = "Source was null"
                });
            }

            var startTime = DateTime.UtcNow;
            var mapped = source.MapTo<TDest>();
            var endTime = DateTime.UtcNow;

            var audit = new MappingAudit
            {
                SourceType = source.GetType(),
                DestinationType = typeof(TDest),
                MappedAt = startTime,
                Duration = endTime - startTime,
                WasSuccessful = mapped is not null
            };

            // Collect property mappings
            if (mapped is not null)
            {
                RecordPropertyMappings(audit, source, mapped, GetCachedProperties(typeof(TDest)), typeMap: null, configuration: null);
            }

            return new AuditedMappingResult<TDest>(mapped, audit);
        }

        /// <summary>
        /// Maps the source object to the destination type using IMapper and returns an audit trail.
        /// </summary>
        /// <typeparam name="TSource">The source type.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="mapper">The mapper instance.</param>
        /// <param name="source">The source object.</param>
        /// <returns>An audited mapping result containing the mapped object and change details.</returns>
        public static AuditedMappingResult<TDest> MapWithAudit<TSource, TDest>(
            this IMapper mapper,
            TSource? source)
            where TDest : new()
        {
            if (source is null)
            {
                return new AuditedMappingResult<TDest>(default, new MappingAudit
                {
                    SourceType = typeof(TSource),
                    DestinationType = typeof(TDest),
                    MappedAt = DateTime.UtcNow,
                    WasSuccessful = false,
                    FailureReason = "Source was null"
                });
            }

            var startTime = DateTime.UtcNow;
            var mapped = mapper.Map<TSource, TDest>(source);
            var endTime = DateTime.UtcNow;

            var audit = new MappingAudit
            {
                SourceType = typeof(TSource),
                DestinationType = typeof(TDest),
                MappedAt = startTime,
                Duration = endTime - startTime,
                WasSuccessful = mapped is not null
            };

            // Collect property mappings
            if (mapped is not null)
            {
                var configuration = (mapper as IConfiguredMapper)?.Configuration;
                var typeMap = configuration?.GetTypeMap(typeof(TSource), typeof(TDest));
                RecordPropertyMappings(audit, source, mapped, GetCachedProperties(typeof(TDest)), typeMap, configuration);
            }

            return new AuditedMappingResult<TDest>(mapped, audit);
        }

        // An ignored member used to be matched by name like any other, so it was reported as
        // mapped and the audit carried the source value the mapper had refused to copy, a
        // password for example.
        //
        // Every other member was matched by name too, so a flattened CustomerName or a [MapFrom]
        // member was reported unmapped though it was filled, and a long into an int was reported
        // mapped though it was dropped. The mapper's own binding decides now.
        private static void RecordPropertyMappings(
            MappingAudit audit,
            object source,
            object mapped,
            PropertyInfo[] destProps,
            ITypeMapConfiguration? typeMap,
            MapperConfiguration? configuration)
        {
            var bound = Mapper.GetBoundMembers(source.GetType(), mapped.GetType());
            var sourceProps = Mapper.GetCachedReadableProperties(source.GetType());

            foreach (var destProp in destProps)
            {
                var destValue = destProp.GetValue(mapped);

                if (destProp.GetCustomAttribute<IgnoreMapAttribute>() != null
                    || typeMap?.IsIgnored(destProp.Name) == true)
                {
                    audit.PropertyMappings.Add(new PropertyMappingInfo
                    {
                        PropertyName = destProp.Name,
                        DestinationValue = destValue,
                        WasMapped = false,
                        DestinationType = destProp.PropertyType
                    });
                    continue;
                }

                if (typeMap?.HasCustomMapping(destProp.Name) == true)
                {
                    audit.PropertyMappings.Add(new PropertyMappingInfo
                    {
                        PropertyName = destProp.Name,
                        DestinationValue = destValue,
                        WasMapped = true,
                        DestinationType = destProp.PropertyType
                    });
                    continue;
                }

                if (!bound.TryGetValue(destProp.Name, out var path)
                    && configuration != null
                    && MemberResolution.TryResolveSource(destProp, sourceProps, out var converted)
                    && converted != null
                    && configuration.GetTypeConverter(converted.PropertyType, destProp.PropertyType) != null)
                {
                    // A CreateConverter member is filled by the fluent mapper, not by the engine's
                    // binding, so asking the binding alone reported it unmapped.
                    path = new MemberInfo[] { converted };
                }

                audit.PropertyMappings.Add(new PropertyMappingInfo
                {
                    PropertyName = destProp.Name,
                    SourcePropertyName = path is null ? null : string.Join(".", path.Select(p => p.Name)),
                    SourceValue = path is null ? null : ReadPath(source, path),
                    DestinationValue = destValue,
                    WasMapped = path is not null,
                    SourceType = path is null ? null : MemberType(path[path.Count - 1]),
                    DestinationType = destProp.PropertyType
                });
            }
        }

        private static object? ReadPath(object source, IReadOnlyList<MemberInfo> path)
        {
            object? value = source;
            for (var i = 0; i < path.Count && value is not null; i++)
            {
                value = path[i] is PropertyInfo property ? property.GetValue(value) : ((FieldInfo)path[i]).GetValue(value);
            }
            return value;
        }

        private static Type MemberType(MemberInfo member) =>
            member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;

        #endregion

        #region Diff / Change Detection

        /// <summary>
        /// Compares two objects and returns the differences.
        /// </summary>
        /// <typeparam name="T">The type of objects to compare.</typeparam>
        /// <param name="original">The original object.</param>
        /// <param name="modified">The modified object.</param>
        /// <returns>A list of property changes between the two objects.</returns>
        public static List<PropertyChange> Diff<T>(this T? original, T? modified)
        {
            var changes = new List<PropertyChange>();

            if (original is null && modified is null) return changes;
            if (original is null)
            {
                changes.Add(new PropertyChange
                {
                    PropertyName = "(object)",
                    OldValue = null,
                    NewValue = modified,
                    ChangeType = ChangeType.Created
                });
                return changes;
            }
            if (modified is null)
            {
                changes.Add(new PropertyChange
                {
                    PropertyName = "(object)",
                    OldValue = original,
                    NewValue = null,
                    ChangeType = ChangeType.Deleted
                });
                return changes;
            }

            var props = GetCachedProperties(typeof(T));

            foreach (var prop in props)
            {
                var oldValue = prop.GetValue(original);
                var newValue = prop.GetValue(modified);

                if (!ValuesEqual(oldValue, newValue))
                {
                    changes.Add(new PropertyChange
                    {
                        PropertyName = prop.Name,
                        PropertyType = prop.PropertyType,
                        OldValue = oldValue,
                        NewValue = newValue,
                        ChangeType = ChangeType.Modified
                    });
                }
            }

            return changes;
        }

        // Collections were compared by reference, so a freshly mapped list always differed from the
        // existing one and WouldChangeOnMap reported a change for two equal lists.
        private static bool ValuesEqual(object? left, object? right)
        {
            if (EqualityComparer<object>.Default.Equals(left, right)) return true;
            if (left is string || right is string) return false;
            if (left is not System.Collections.IEnumerable a || right is not System.Collections.IEnumerable b) return false;

            var ea = a.GetEnumerator();
            var eb = b.GetEnumerator();
            while (true)
            {
                var hasA = ea.MoveNext();
                var hasB = eb.MoveNext();
                if (hasA != hasB) return false;
                if (!hasA) return true;
                if (!ValuesEqual(ea.Current, eb.Current)) return false;
            }
        }

        /// <summary>
        /// Maps source to destination and compares with an existing destination to detect changes.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="existingDestination">The existing destination object to compare against.</param>
        /// <returns>A change detection result with mapped object and list of changes.</returns>
        public static ChangeDetectionResult<TDest> MapAndDetectChanges<TDest>(
            this object? source,
            TDest? existingDestination)
            where TDest : new()
        {
            if (source is null)
            {
                return new ChangeDetectionResult<TDest>(default, new List<PropertyChange>(), false);
            }

            var mapped = source.MapTo<TDest>();
            var changes = existingDestination.Diff(mapped);

            return new ChangeDetectionResult<TDest>(mapped, changes, changes.Count > 0);
        }

        /// <summary>
        /// Maps source to destination using IMapper and compares with existing destination.
        /// </summary>
        /// <typeparam name="TSource">The source type.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="mapper">The mapper instance.</param>
        /// <param name="source">The source object.</param>
        /// <param name="existingDestination">The existing destination object to compare against.</param>
        /// <returns>A change detection result with mapped object and list of changes.</returns>
        public static ChangeDetectionResult<TDest> MapAndDetectChanges<TSource, TDest>(
            this IMapper mapper,
            TSource? source,
            TDest? existingDestination)
            where TDest : new()
        {
            if (source is null)
            {
                return new ChangeDetectionResult<TDest>(default, new List<PropertyChange>(), false);
            }

            var mapped = mapper.Map<TSource, TDest>(source);
            var changes = existingDestination.Diff(mapped);

            return new ChangeDetectionResult<TDest>(mapped, changes, changes.Count > 0);
        }

        #endregion

        #region HasChanges

        /// <summary>
        /// Checks if mapping would result in any changes to the destination.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="existingDestination">The existing destination to compare against.</param>
        /// <returns>True if mapping would result in changes.</returns>
        public static bool WouldChangeOnMap<TDest>(this object? source, TDest? existingDestination)
            where TDest : new()
        {
            if (source is null) return false;

            var mapped = source.MapTo<TDest>();
            var changes = existingDestination.Diff(mapped);

            return changes.Count > 0;
        }

        /// <summary>
        /// Gets only the changed property values after mapping.
        /// </summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <param name="existingDestination">The existing destination to compare against.</param>
        /// <returns>Dictionary of changed property names and their new values.</returns>
        public static Dictionary<string, object?> GetChangedValues<TDest>(
            this object? source,
            TDest? existingDestination)
            where TDest : new()
        {
            var result = source.MapAndDetectChanges(existingDestination);
            return result.Changes.ToDictionary(c => c.PropertyName, c => c.NewValue);
        }

        #endregion
    }

    #region Result Types

    /// <summary>
    /// Result of an audited mapping operation.
    /// </summary>
    /// <typeparam name="T">The destination type.</typeparam>
    public class AuditedMappingResult<T>
    {
        /// <summary>
        /// The mapped value.
        /// </summary>
        public T? Value { get; }

        /// <summary>
        /// The audit information for the mapping.
        /// </summary>
        public MappingAudit Audit { get; }

        /// <summary>
        /// Whether the mapping was successful.
        /// </summary>
        public bool IsSuccess => Audit.WasSuccessful;

        /// <summary>Pairs a mapped value with the audit describing how it was produced.</summary>
        /// <param name="value">The mapped value, or null when the source was null.</param>
        /// <param name="audit">The record of what was mapped, skipped and converted.</param>
        public AuditedMappingResult(T? value, MappingAudit audit)
        {
            Value = value;
            Audit = audit;
        }

        /// <summary>
        /// Gets the mapped value or throws if unsuccessful.
        /// </summary>
        public T GetValueOrThrow()
        {
            if (!IsSuccess || Value is null)
            {
                throw new InvalidOperationException(
                    Audit.FailureReason ?? "Mapping was unsuccessful");
            }
            return Value;
        }
    }

    /// <summary>
    /// Audit information for a mapping operation.
    /// </summary>
    public class MappingAudit
    {
        /// <summary>
        /// The source type.
        /// </summary>
        public Type? SourceType { get; set; }

        /// <summary>
        /// The destination type.
        /// </summary>
        public Type? DestinationType { get; set; }

        /// <summary>
        /// When the mapping occurred.
        /// </summary>
        public DateTime MappedAt { get; set; }

        /// <summary>
        /// How long the mapping took.
        /// </summary>
        public TimeSpan Duration { get; set; }

        /// <summary>
        /// Whether the mapping was successful.
        /// </summary>
        public bool WasSuccessful { get; set; }

        /// <summary>
        /// Reason for failure if unsuccessful.
        /// </summary>
        public string? FailureReason { get; set; }

        /// <summary>
        /// Details about each property mapping.
        /// </summary>
        public List<PropertyMappingInfo> PropertyMappings { get; set; } = new();

        /// <summary>
        /// Gets the mapped property count.
        /// </summary>
        public int MappedPropertyCount => PropertyMappings.Count(p => p.WasMapped);

        /// <summary>
        /// Gets the unmapped property count.
        /// </summary>
        public int UnmappedPropertyCount => PropertyMappings.Count(p => !p.WasMapped);

        /// <summary>
        /// Gets the names of unmapped properties.
        /// </summary>
        public IEnumerable<string> UnmappedProperties =>
            PropertyMappings.Where(p => !p.WasMapped).Select(p => p.PropertyName);
    }

    /// <summary>
    /// Information about a single property mapping.
    /// </summary>
    public class PropertyMappingInfo
    {
        /// <summary>
        /// The destination property name.
        /// </summary>
        public string PropertyName { get; set; } = string.Empty;

        /// <summary>
        /// The source property name (if mapped).
        /// </summary>
        public string? SourcePropertyName { get; set; }

        /// <summary>
        /// The source value.
        /// </summary>
        public object? SourceValue { get; set; }

        /// <summary>
        /// The destination value.
        /// </summary>
        public object? DestinationValue { get; set; }

        /// <summary>
        /// Whether this property was mapped from source.
        /// </summary>
        public bool WasMapped { get; set; }

        /// <summary>
        /// The source property type.
        /// </summary>
        public Type? SourceType { get; set; }

        /// <summary>
        /// The destination property type.
        /// </summary>
        public Type? DestinationType { get; set; }
    }

    /// <summary>
    /// Result of a change detection operation.
    /// </summary>
    /// <typeparam name="T">The destination type.</typeparam>
    public class ChangeDetectionResult<T>
    {
        /// <summary>
        /// The mapped value.
        /// </summary>
        public T? Value { get; }

        /// <summary>
        /// List of property changes detected.
        /// </summary>
        public List<PropertyChange> Changes { get; }

        /// <summary>
        /// Whether any changes were detected.
        /// </summary>
        public bool HasChanges { get; }

        /// <summary>Pairs a mapped value with the property changes detected against the destination.</summary>
        /// <param name="value">The mapped value.</param>
        /// <param name="changes">One entry per property whose value differs.</param>
        /// <param name="hasChanges">Whether any property changed.</param>
        public ChangeDetectionResult(T? value, List<PropertyChange> changes, bool hasChanges)
        {
            Value = value;
            Changes = changes;
            HasChanges = hasChanges;
        }

        /// <summary>
        /// Gets changes for a specific property.
        /// </summary>
        public PropertyChange? GetChange(string propertyName)
        {
            return Changes.FirstOrDefault(c =>
                c.PropertyName.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>
    /// Represents a change to a property.
    /// </summary>
    public class PropertyChange
    {
        /// <summary>
        /// The property name.
        /// </summary>
        public string PropertyName { get; set; } = string.Empty;

        /// <summary>
        /// The property type.
        /// </summary>
        public Type? PropertyType { get; set; }

        /// <summary>
        /// The old value.
        /// </summary>
        public object? OldValue { get; set; }

        /// <summary>
        /// The new value.
        /// </summary>
        public object? NewValue { get; set; }

        /// <summary>
        /// The type of change.
        /// </summary>
        public ChangeType ChangeType { get; set; }
    }

    /// <summary>
    /// Types of changes that can be detected.
    /// </summary>
    public enum ChangeType
    {
        /// <summary>
        /// Object was created.
        /// </summary>
        Created,

        /// <summary>
        /// Property was modified.
        /// </summary>
        Modified,

        /// <summary>
        /// Object was deleted.
        /// </summary>
        Deleted
    }

    #endregion
}
