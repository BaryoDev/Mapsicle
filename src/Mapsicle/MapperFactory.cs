using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;

namespace Mapsicle
{
    /// <summary>
    /// Factory for creating scoped mapper instances with isolated caches.
    /// </summary>
    public static class MapperFactory
    {
        /// <summary>
        /// Creates a new mapper instance with its own isolated cache.
        /// </summary>
        public static IMapperInstance Create(MapperOptions? options = null)
        {
            return new MapperInstance(options ?? new MapperOptions());
        }
    }

    /// <summary>
    /// Configuration options for mapper instances.
    /// </summary>
    public class MapperOptions
    {
        /// <summary>
        /// Maximum number of cached mapping delegates. Default: 1000.
        /// </summary>
        public int MaxCacheSize { get; set; } = 1000;

        private int _maxDepth = 32;

        /// <summary>
        /// The depth past which the mapper checks for circular references. Default: 32.
        /// A value below 1 is rejected and the default is kept.
        /// </summary>
        /// <remarks>
        /// Past this depth mapping stops when the same source instance repeats on the current path,
        /// or when the thread is close to running out of stack, which is the rule
        /// <see cref="Mapper.MaxDepth"/> follows. An acyclic graph deeper than this maps whole.
        ///
        /// This used to accept 0, and 0 disables the mapper completely: the first depth check fails
        /// before any property is read, so every call returns the destination default with nothing
        /// logged and nothing thrown. A zeroed or defaulted configuration field silently turned the
        /// whole mapper into a no-op that still looked like it ran.
        ///
        /// Guarding here matches <see cref="Mapper.MaxDepth"/>, whose setter has always refused a
        /// non-positive value. The two were inconsistent, and the one people configure through an
        /// options object was the unguarded one.
        /// </remarks>
        public int MaxDepth
        {
            get => _maxDepth;
            set => _maxDepth = value > 0 ? value : 32;
        }

        /// <summary>
        /// Logger for diagnostic output. Null disables logging.
        /// </summary>
        public Action<string>? Logger { get; set; }
    }

    /// <summary>
    /// Scoped mapper instance with isolated cache.
    /// </summary>
    public interface IMapperInstance : IDisposable
    {
        /// <summary>Maps source to new instance of T.</summary>
        T? MapTo<T>(object? source);

        /// <summary>Maps collection to List of T.</summary>
        List<T> MapTo<T>(System.Collections.IEnumerable? source);

        /// <summary>Maps source properties to existing destination.</summary>
        TDest Map<TDest>(object? source, TDest destination);

        /// <summary>Clears the instance cache.</summary>
        void ClearCache();

        /// <summary>Gets cache statistics.</summary>
        MapperCacheInfo CacheInfo();
    }

    internal sealed class MapperInstance : IMapperInstance
    {
        private readonly LruCache<(Type, Type), Delegate> _mapToCache;
        private readonly LruCache<(Type, Type), Action<object, object>> _mapCache;
        private readonly MapperOptions _options;
        private readonly AsyncLocal<PathBranch?> _branch = new();
        private bool _disposed;

        // PropertyInfo cache for this instance
        private readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

        public MapperInstance(MapperOptions options)
        {
            _options = options;
            _mapToCache = new LruCache<(Type, Type), Delegate>(options.MaxCacheSize);
            _mapCache = new LruCache<(Type, Type), Action<object, object>>(options.MaxCacheSize);
        }

        public T? MapTo<T>(object? source)
        {
            ThrowIfDisposed();
            if (source is null) return default;

            var key = (source.GetType(), typeof(T));
            var destType = typeof(T);

            // Fast path for primitives - no depth tracking needed
            if (destType.IsValueType || destType == typeof(string))
            {
                if (_mapToCache.TryGetValue(key, out var cachedMapper))
                {
                    return ((Func<object, T>)cachedMapper)(source);
                }
            }

            var branch = Enter(source, destType);
            if (branch is null) return default;

            try
            {
                // Use THIS instance's cache, not static Mapper. Asked first, because the factory
                // lambda captures this mapper and so is a new delegate on every call.
                if (!_mapToCache.TryGetValue(key, out var cached))
                {
                    cached = _mapToCache.GetOrAdd(key, k => BuildMapToDelegate<T>(k.Item1, k.Item2));
                }

                return ((Func<object, T>)cached)(source);
            }
            finally
            {
                branch.Leave();
            }
        }

        /// <summary>Puts the map on the path, or refuses it.</summary>
        /// <remarks>
        /// Kept out of <see cref="MapTo{T}(object)"/>, which runs once per level of a deep graph: its
        /// locals there made each level take more stack, and a chain the stack guard let through
        /// whole was cut short.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private PathBranch? Enter(object source, Type destination)
        {
            var branch = BranchHere();
            var depth = branch.Count;
            var checksInstances = Mapper.CanReachItself(source.GetType());
            if (!TryEnter(branch, source, destination, depth, checksInstances)) return null;

            branch.Push(source, destination, checksInstances || depth >= _options.MaxDepth);
            return branch;
        }

        /// <summary>The path of the maps this thread is in, for this mapper.</summary>
        /// <remarks>
        /// A branch is changed only by the thread that owns it, and only last in, first out, so it
        /// holds exactly the maps below the current one. A task started inside a map inherits the
        /// branch, finds it owned by another thread and starts its own from a copy, so it sees its
        /// ancestors and nothing its siblings add. The branch stays with the flow after a map
        /// returns, so a warm map allocates nothing for it.
        /// </remarks>
        private PathBranch BranchHere()
        {
            var branch = _branch.Value;
            var thread = Environment.CurrentManagedThreadId;
            if (branch != null && branch.Thread == thread) return branch;

            var own = branch is null ? new PathBranch(thread) : branch.Fork(thread);
            _branch.Value = own;
            return own;
        }

        /// <summary>How many path lookups the current branch has made. For tests.</summary>
        internal long PathLookups => _branch.Value?.Lookups ?? 0;

        private sealed class PathBranch
        {
            private struct Entry
            {
                internal object Source;
                internal Type Destination;
                internal bool Checked;
            }

            internal readonly int Thread;
            internal int Count;
            internal long Lookups;
            private Entry[] _entries;

            // The entries a later map looks for: those of types that can reach themselves, and any
            // past MaxDepth, as the static mapper records them. Keyed by instance and destination.
            private readonly HashSet<(object, Type)> _checked = new(PathKeyIdentity.Instance);

            internal PathBranch(int thread)
            {
                Thread = thread;
                _entries = new Entry[16];
            }

            private PathBranch(int thread, Entry[] entries, int count)
                : this(thread)
            {
                if (entries.Length > _entries.Length) _entries = new Entry[entries.Length];
                Array.Copy(entries, _entries, count);
                Count = count;
                for (var i = 0; i < count; i++)
                {
                    if (_entries[i].Checked) _checked.Add((_entries[i].Source, _entries[i].Destination));
                }
            }

            internal bool Contains(object source, Type destination)
            {
                Lookups++;
                return _checked.Contains((source, destination));
            }

            // Locked only so a fork on another thread copies a consistent path. The owner never
            // waits on anyone else, so the lock is uncontended unless a task forks right then.
            internal void Push(object source, Type destination, bool isChecked)
            {
                lock (this)
                {
                    if (Count == _entries.Length) Array.Resize(ref _entries, Count * 2);
                    _entries[Count++] = new Entry { Source = source, Destination = destination, Checked = isChecked };
                    if (isChecked) _checked.Add((source, destination));
                }
            }

            internal void Leave()
            {
                lock (this)
                {
                    var entry = _entries[--Count];
                    _entries[Count] = default;
                    if (entry.Checked) _checked.Remove((entry.Source, entry.Destination));
                }
            }

            internal PathBranch Fork(int thread)
            {
                lock (this)
                {
                    return new PathBranch(thread, _entries, Count);
                }
            }
        }

        private sealed class PathKeyIdentity : IEqualityComparer<(object, Type)>
        {
            internal static readonly PathKeyIdentity Instance = new();

            public bool Equals((object, Type) x, (object, Type) y) =>
                ReferenceEquals(x.Item1, y.Item1) && x.Item2 == y.Item2;

            public int GetHashCode((object, Type) key) =>
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(key.Item1) ^ key.Item2.GetHashCode();
        }

        /// <summary>The static mapper's depth rule: past MaxDepth, stop on a repeat, not a number.</summary>
        /// <remarks>
        /// This used to stop at MaxDepth outright, so an acyclic chain of 40 came back holding 32
        /// while the static mapper returned all 40. The factory is the oracle the generator's
        /// conformance suite compares against, so a lane that truncates here hides a lane that
        /// does not.
        /// </remarks>
        /// <param name="branch">The path it enters from.</param>
        /// <param name="source">The instance entering the level.</param>
        /// <param name="destination">
        /// What it is mapped into. The same source into another type is a second map, not a repeat.
        /// </param>
        /// <param name="depth">The level it enters at.</param>
        /// <param name="checksInstances">
        /// Set for a type that can hold its own type again. Its instances are checked from the
        /// first level, because below the ceiling a cycle through a collection otherwise expands
        /// once per element at every level.
        /// </param>
        private bool TryEnter(PathBranch branch, object source, Type destination, int depth, bool checksInstances)
        {
            if (depth < _options.MaxDepth)
            {
                if (!checksInstances) return true;
            }
            else if (depth >= Mapper.StackGuardDepth)
            {
                _options.Logger?.Invoke($"[Mapsicle] Depth {Mapper.StackGuardDepth} reached, stopping to protect the stack");
                return false;
            }
            else if (!Mapper.HasStackHeadroom())
            {
                _options.Logger?.Invoke($"[Mapsicle] Stack nearly exhausted at depth {depth}, stopping to protect the process");
                return false;
            }

            if (branch.Contains(source, destination))
            {
                _options.Logger?.Invoke("[Mapsicle] Circular reference reached, the same instance is already being mapped");
                return false;
            }

            return true;
        }

        public List<T> MapTo<T>(System.Collections.IEnumerable? source)
        {
            ThrowIfDisposed();
            if (source is null) return new List<T>();

            // Pre-allocate if count is known
            List<T> result;
            if (source is System.Collections.ICollection collection)
            {
                result = new List<T>(collection.Count);
            }
            else
            {
                result = new List<T>();
            }

            // Get the item mapper once, then apply to all items
            Type? itemType = null;
            Func<object, T>? itemMapper = null;

            // Items that can lead back to their own type are checked one instance at a time.
            bool perItem = false;
            PathBranch? branch = null;

            foreach (var item in source)
            {
                if (item is null)
                {
                    result.Add(default!);
                    continue;
                }

                // Same reason as the static Mapper: the cached delegate casts to one runtime
                // type, so a mixed collection threw InvalidCastException on the first item of a
                // different type. Map that item through its own delegate instead.
                if (itemMapper is not null && item.GetType() != itemType)
                {
                    result.Add(MapTo<T>(item)!);
                    continue;
                }

                // Lazily get mapper for first non-null item type
                if (itemMapper is null)
                {
                    itemType = item.GetType();
                    var key = (itemType, typeof(T));
                    itemMapper = (Func<object, T>)_mapToCache.GetOrAdd(key, k => BuildMapToDelegate<T>(k.Item1, k.Item2));
                    perItem = Mapper.CanReachItself(itemType);
                }

                if (!perItem)
                {
                    result.Add(itemMapper(item)!);
                    continue;
                }

                // The item is on the path for whatever it maps. Through the cached delegate,
                // not the single-object door, which would look the delegate up again per item.
                branch ??= BranchHere();
                if (!TryEnter(branch, item, typeof(T), branch.Count, true))
                {
                    result.Add(default!);
                    continue;
                }

                branch.Push(item, typeof(T), true);
                try
                {
                    result.Add(itemMapper(item)!);
                }
                finally
                {
                    branch.Leave();
                }
            }

            return result;
        }

        public TDest Map<TDest>(object? source, TDest destination)
        {
            ThrowIfDisposed();
            if (source is null || destination is null) return destination;

            var key = (source.GetType(), typeof(TDest));

            var mapAction = _mapCache.GetOrAdd(
                key, k => Mapper.BuildInPlaceMapper(k.Item1, k.Item2, null, BuildNestedMapCall));

            if (!typeof(TDest).IsValueType)
            {
                mapAction(source, destination!);
                return destination;
            }

            // Written through a box, so the box is the result. See Mapper.Map.
            object boxed = destination!;
            mapAction(source, boxed);
            return (TDest)boxed;
        }

        public void ClearCache()
        {
            ThrowIfDisposed();
            _mapToCache.Clear();
            _mapCache.Clear();
            _propertyCache.Clear();
        }

        public MapperCacheInfo CacheInfo()
        {
            ThrowIfDisposed();
            return new MapperCacheInfo(_mapToCache.Count, _mapCache.Count);
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _mapToCache.Clear();
                _mapCache.Clear();
                _propertyCache.Clear();
                _disposed = true;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(MapperInstance));
        }

        #region Expression Building

        private PropertyInfo[] GetProperties(Type type)
        {
            return _propertyCache.GetOrAdd(type, t =>
                t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0)
                    .ToArray());
        }

        private Delegate BuildMapToDelegate<T>(Type sourceType, Type destType)
        {
            DynamicCodeGuard.EnsureSupported(sourceType, destType);
            var sourceParam = Expression.Parameter(typeof(object), "source");
            bool isSourceVisible = sourceType.IsVisible;
            var typedSource = Expression.Convert(sourceParam, sourceType);

            // Direct Primitive/Value Mapping, through the shared cascade. The reduced copy that was
            // here covered assignable types and ToString only, so MapTo<long>(5) returned 0.
            if ((sourceType.IsValueType || sourceType == typeof(string))
                && !PropertyConversion.IsNestedPair(sourceType, destType))
            {
                var direct = PropertyConversion.TryBuild(typedSource, sourceType, destType, BuildNestedMapCall);
                if (direct is not null)
                {
                    return Expression.Lambda<Func<object, T>>(direct, sourceParam).Compile();
                }
            }

            // Collection Mapping
            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(sourceType) &&
                typeof(System.Collections.IEnumerable).IsAssignableFrom(destType) &&
                sourceType != typeof(string) && destType != typeof(string))
            {
                return BuildCollectionMapper<T>(sourceType, destType, sourceParam);
            }

            var bindings = new List<MemberBinding>();
            var sourceProps = GetProperties(sourceType).Where(p => p.GetGetMethod() != null).ToArray();
            var destProps = GetProperties(destType);

            // Parameterless Constructor Path
            if (destType.GetConstructor(Type.EmptyTypes) != null || destType.IsValueType)
            {
                foreach (var destProp in destProps)
                {
                    if (!destProp.CanWrite) continue;
                    if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)) continue;

                    if (sourceProp != null)
                    {
                        var binding = CreatePropertyBinding(destProp, sourceProp, typedSource, sourceParam, isSourceVisible);
                        if (binding != null) bindings.Add(binding);
                    }
                    else
                    {
                        var flattenedBinding = Mapper.TryBindFlattenedPath(destProp, sourceProps, typedSource);
                        if (flattenedBinding != null) bindings.Add(flattenedBinding);
                    }
                }
                var init = Expression.MemberInit(Expression.New(destType), bindings);
                var body = Mapper.WithFilledCollections(init, sourceType, destType, typedSource);
                return Expression.Lambda<Func<object, T>>(body, sourceParam).Compile();
            }

            // Constructor / Record Path
            var ctor = destType.GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
                .FirstOrDefault();

            if (ctor != null)
            {
                var args = new List<Expression>();
                var ctorParams = ctor.GetParameters();
                var rules = MemberResolution.ResolveConstructor(ctor);
                var readable = Array.FindAll(sourceProps, p => p.GetGetMethod() != null);
                for (int paramIdx = 0; paramIdx < ctorParams.Length; paramIdx++)
                {
                    var param = ctorParams[paramIdx];
                    if (rules[paramIdx].Ignored)
                    {
                        args.Add(MemberResolution.OmittedArgument(param, rules[paramIdx]));
                        continue;
                    }

                    var sourceProp = MemberResolution.FindSourceProperty(
                        readable, rules[paramIdx].SourceName, param.Name ?? string.Empty);

                    if (sourceProp != null)
                    {
                        var propExp = Expression.Property(typedSource, sourceProp);
                        var value = PropertyConversion.TryBuild(
                            propExp, sourceProp.PropertyType, param.ParameterType, BuildNestedMapCall);
                        args.Add(value ?? Expression.Default(param.ParameterType));
                    }
                    else
                    {
                        args.Add(Expression.Default(param.ParameterType));
                    }
                }
                var newExp = Expression.New(ctor, args);
                var body = Mapper.CompleteConstructedDestination(
                    ctor, newExp, destProps, typedSource, sourceProps, BuildNestedMapCall);
                return Expression.Lambda<Func<object, T>>(body, sourceParam).Compile();
            }

            return Expression.Lambda<Func<object, T>>(Expression.Default(destType), sourceParam).Compile();
        }

        private Delegate BuildCollectionMapper<T>(Type sourceType, Type destType, ParameterExpression sourceParam)
        {
            var destEnumerableInt = destType.GetInterfaces()
                .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));

            Type targetItemType = typeof(object);
            if (destEnumerableInt != null)
            {
                targetItemType = destEnumerableInt.GetGenericArguments()[0];
            }
            else if (destType.IsGenericType)
            {
                targetItemType = destType.GetGenericArguments()[0];
            }
            else if (destType.IsArray)
            {
                targetItemType = destType.GetElementType()!;
            }

            // Call this instance's MapTo<T>(IEnumerable) instead of static Mapper
            var mapCollectionMethod = typeof(MapperInstance)
                .GetMethod(nameof(MapTo), new[] { typeof(System.Collections.IEnumerable) })!
                .MakeGenericMethod(targetItemType);

            var instanceExpr = Expression.Constant(this);
            var call = Expression.Call(instanceExpr, mapCollectionMethod,
                Expression.Convert(sourceParam, typeof(System.Collections.IEnumerable)));

            if (destType.IsArray)
            {
                var toArrayMethod = typeof(Enumerable).GetMethod("ToArray")!.MakeGenericMethod(targetItemType);
                var toArrayCall = Expression.Call(toArrayMethod, call);
                return Expression.Lambda<Func<object, T>>(Expression.Convert(toArrayCall, destType), sourceParam).Compile();
            }

            if (destType.IsAssignableFrom(typeof(List<>).MakeGenericType(targetItemType)))
            {
                return Expression.Lambda<Func<object, T>>(Expression.Convert(call, destType), sourceParam).Compile();
            }

            // Keys and values mapped separately, as the static path does. Mapping each
            // KeyValuePair as an object gave a default pair with a null key, and the dictionary
            // constructor threw ArgumentNullException on the first one.
            if (targetItemType.IsGenericType
                && targetItemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                && typeof(System.Collections.IDictionary).IsAssignableFrom(sourceType))
            {
                var pairArgs = targetItemType.GetGenericArguments();

                if (destType.IsAssignableFrom(typeof(Dictionary<,>).MakeGenericType(pairArgs)))
                {
                    var buildDictionary = typeof(MapperInstance)
                        .GetMethod(nameof(BuildMappedDictionary), BindingFlags.NonPublic | BindingFlags.Instance)!
                        .MakeGenericMethod(pairArgs);

                    var dictionary = Expression.Call(Expression.Constant(this), buildDictionary, sourceParam);
                    return Expression.Lambda<Func<object, T>>(Expression.Convert(dictionary, destType), sourceParam).Compile();
                }
            }

            // Same materialisation the static path uses: a collection that is not assignable from
            // List<T> is built through its IEnumerable<T> constructor rather than being left at
            // default, which is what silently emptied a HashSet destination. Guarded the same way
            // too: a SortedSet of items with no ordering threw from the factory and not from the
            // static mapper.
            var fromEnumerable = destType.GetConstructor(
                new[] { typeof(IEnumerable<>).MakeGenericType(targetItemType) });

            if (fromEnumerable != null)
            {
                var exception = Expression.Parameter(typeof(Exception), "ex");
                var built = Expression.Convert(Expression.New(fromEnumerable, call), destType);

                var guarded = Expression.TryCatch(
                    built,
                    Expression.Catch(
                        exception,
                        Expression.Call(
                            Expression.Constant(this),
                            typeof(MapperInstance)
                                .GetMethod(nameof(LogCollectionFallback), BindingFlags.NonPublic | BindingFlags.Instance)!
                                .MakeGenericMethod(destType),
                            exception)));

                return Expression.Lambda<Func<object, T>>(guarded, sourceParam).Compile();
            }

            return Expression.Lambda<Func<object, T>>(Expression.Default(destType), sourceParam).Compile();
        }

        private TCollection LogCollectionFallback<TCollection>(Exception ex)
        {
            _options.Logger?.Invoke(
                $"[Mapsicle] Could not build {typeof(TCollection).Name} from the mapped items: {ex.Message}. " +
                "The destination was left at its default.");
            return default!;
        }

        private Dictionary<TKey, TValue> BuildMappedDictionary<TKey, TValue>(object? source)
            where TKey : notnull
        {
            var result = new Dictionary<TKey, TValue>();
            if (source is not System.Collections.IDictionary dictionary) return result;

            foreach (System.Collections.DictionaryEntry entry in dictionary)
            {
                var key = MapTo<TKey>(entry.Key);
                if (key is null) continue;

                result[key] = entry.Value is null ? default! : MapTo<TValue>(entry.Value)!;
            }

            return result;
        }

        private static PropertyInfo? FindSourceProperty(PropertyInfo[] sourceProps, string primaryName, string fallbackName)
        {
            return sourceProps.FirstOrDefault(p => p.Name.Equals(primaryName, StringComparison.OrdinalIgnoreCase) && p.GetGetMethod() != null)
                ?? sourceProps.FirstOrDefault(p => p.Name.Equals(fallbackName, StringComparison.OrdinalIgnoreCase) && p.GetGetMethod() != null);
        }

        private MemberBinding? CreatePropertyBinding(PropertyInfo destProp, PropertyInfo sourceProp,
            Expression typedSource, ParameterExpression sourceParam, bool isSourceVisible)
        {
            Expression propExp;
            if (isSourceVisible && sourceProp.GetGetMethod()?.IsPublic == true)
            {
                propExp = Expression.Property(typedSource, sourceProp);
            }
            else
            {
                var getValue = typeof(PropertyInfo).GetMethod("GetValue", new[] { typeof(object), typeof(object[]) })!;
                var call = Expression.Call(Expression.Constant(sourceProp), getValue, sourceParam, Expression.Constant(null, typeof(object[])));
                propExp = Expression.Convert(call, sourceProp.PropertyType);
            }

            var value = PropertyConversion.TryBuild(
                propExp, sourceProp.PropertyType, destProp.PropertyType, BuildNestedMapCall);

            return value is null ? null : Expression.Bind(destProp, value);
        }

        /// <summary>
        /// Recurses through <em>this instance's</em> MapTo, so a nested object uses the instance
        /// cache and depth tracking rather than the static mapper's.
        /// </summary>
        private Expression BuildNestedMapCall(Expression propExp, Type targetType)
        {
            var mapMethod = MapToObjectOverload.MakeGenericMethod(targetType);
            return Expression.Call(Expression.Constant(this), mapMethod, Expression.Convert(propExp, typeof(object)));
        }

        private static readonly MethodInfo MapToObjectOverload =
            typeof(MapperInstance).GetMethod(nameof(MapTo), new[] { typeof(object) })
            ?? throw new InvalidOperationException(
                "MapperInstance.MapTo<T>(object) was not found. Renaming or changing that overload breaks nested mapping.");

        private MemberBinding? TryCreateFlattenedBinding(PropertyInfo destProp, PropertyInfo[] sourceProps,
            Expression typedSource, ParameterExpression sourceParam, bool isSourceVisible)
        {
            string destName = destProp.Name;

            foreach (var sourceProp in sourceProps)
            {
                if (!sourceProp.PropertyType.IsClass || sourceProp.PropertyType == typeof(string)) continue;
                if (!destName.StartsWith(sourceProp.Name, StringComparison.OrdinalIgnoreCase)) continue;

                string remainder = destName.Substring(sourceProp.Name.Length);
                if (string.IsNullOrEmpty(remainder)) continue;

                var nestedProps = sourceProp.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0 && p.GetGetMethod() != null);

                var nestedProp = nestedProps.FirstOrDefault(p => p.Name.Equals(remainder, StringComparison.OrdinalIgnoreCase));
                if (nestedProp != null && destProp.PropertyType.IsAssignableFrom(nestedProp.PropertyType))
                {
                    var parentAccess = Expression.Property(typedSource, sourceProp);
                    var nestedAccess = Expression.Property(parentAccess, nestedProp);

                    var nullCheck = Expression.Equal(parentAccess, Expression.Constant(null, sourceProp.PropertyType));
                    var safeAccess = Expression.Condition(
                        nullCheck,
                        Expression.Default(destProp.PropertyType),
                        Expression.Convert(nestedAccess, destProp.PropertyType)
                    );

                    return Expression.Bind(destProp, safeAccess);
                }
            }

            return null;
        }

        #endregion
    }
}
