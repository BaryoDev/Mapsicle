using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Mapsicle
{
    #region Attributes

    /// <summary>
    /// Marks a property to be ignored during mapping.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class IgnoreMapAttribute : Attribute { }

    /// <summary>
    /// Specifies the source property name to map from.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class MapFromAttribute : Attribute
    {
        /// <summary>The name of the source property to read this member from.</summary>
        public string SourcePropertyName { get; }

        /// <summary>Maps this member from a source property with a different name.</summary>
        /// <param name="sourcePropertyName">The source property name.</param>
        public MapFromAttribute(string sourcePropertyName) => SourcePropertyName = sourcePropertyName;
    }

    #endregion

    #region Cache Info

    /// <summary>
    /// Contains information about the mapper cache state.
    /// </summary>
    public readonly struct MapperCacheInfo
    {
        /// <summary>Cache sizes with no statistics, used when counting is not active.</summary>
        /// <param name="mapToEntries">Number of cached MapTo delegates.</param>
        /// <param name="mapEntries">Number of cached in-place Map delegates.</param>
        public MapperCacheInfo(int mapToEntries, int mapEntries)
        {
            MapToEntries = mapToEntries;
            MapEntries = mapEntries;
            Hits = 0;
            Misses = 0;
        }

        /// <summary>Cache sizes together with the hit and miss counts.</summary>
        /// <param name="mapToEntries">Number of cached MapTo delegates.</param>
        /// <param name="mapEntries">Number of cached in-place Map delegates.</param>
        /// <param name="hits">Reads served from the cache.</param>
        /// <param name="misses">Reads that had to build a delegate.</param>
        public MapperCacheInfo(int mapToEntries, int mapEntries, long hits, long misses)
        {
            MapToEntries = mapToEntries;
            MapEntries = mapEntries;
            Hits = hits;
            Misses = misses;
        }

        /// <summary>Number of cached MapTo delegates.</summary>
        public int MapToEntries { get; }

        /// <summary>Number of cached in-place Map delegates.</summary>
        public int MapEntries { get; }

        /// <summary>Total cached delegates across both caches.</summary>
        public int Total => MapToEntries + MapEntries;

        /// <summary>
        /// Number of cache hits. Zero unless <see cref="Mapper.UseLruCache"/> is enabled.
        /// </summary>
        /// <remarks>
        /// Only the bounded cache counts, because it is the only one with a capacity worth tuning
        /// against a hit ratio, and because an atomic increment on every call of the default warm
        /// path would cost more than the number is worth.
        /// </remarks>
        public long Hits { get; }

        /// <summary>
        /// Number of cache misses. Zero unless <see cref="Mapper.UseLruCache"/> is enabled.
        /// </summary>
        public long Misses { get; }

        /// <summary>
        /// Cache hit ratio, from 0.0 to 1.0. Zero when nothing has been counted, which includes
        /// every case where <see cref="Mapper.UseLruCache"/> is off.
        /// </summary>
        public double HitRatio => Hits + Misses > 0 ? (double)Hits / (Hits + Misses) : 0.0;
    }

    #endregion

    /// <summary>
    /// Maps objects by convention, with no configuration and no registration.
    /// </summary>
    /// <remarks>
    /// Every entry point compiles a delegate on the first map of a given type pair and caches it, so
    /// the cost of the conversion rules is paid once rather than per call. The rules themselves are
    /// stated in one place, so the answer does not depend on which entry point was used.
    /// </remarks>
    public static class Mapper
    {
        // Unbounded caches (default for backward compatibility)
        private static readonly ConcurrentDictionary<(Type, Type), Delegate> _mapToCache = new();
        private static readonly ConcurrentDictionary<(Type, Type), Action<object, object>> _mapCache = new();

        // LRU caches (optional, for memory-bounded operation)
        private static volatile LruCache<(Type, Type), Delegate>? _lruMapToCache;
        private static volatile LruCache<(Type, Type), Action<object, object>>? _lruMapCache;

        // PropertyInfo caches for performance - separate readable/writable for faster lookup
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _readablePropertyCache = new();
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> _writablePropertyCache = new();

        // The dictionary entry point has no compiled plan, so without this it read the destination's
        // properties and attributes again for every constructor parameter on every call.
        private static readonly ConcurrentDictionary<ConstructorInfo, ConstructorParameterRule[]> _constructorRuleCache = new();

        // Per-type "can this type participate in a cycle" answers so warm paths can skip depth tracking safely
        private static readonly ConcurrentDictionary<Type, int> _needsDepthTrackingCache = new();

        // What the cache above holds. A type with no nested reference counts nothing. A type that
        // holds one counts depth. A type that can hold its own type again, some members down, also
        // has its instances checked against the path from the first level.
        private const int NoDepth = 0;
        private const int CountsDepth = 1;
        private const int ChecksInstances = 2;

        // Per type: whether a finished copy of an instance is reused for the rest of the call.
        private static readonly ConcurrentDictionary<Type, bool> _reusesCopiesCache = new();

        // OPTIMIZATION: Use ThreadStatic instead of AsyncLocal for zero-allocation depth tracking
        [ThreadStatic]
        private static int _mappingDepth;

        // Bumped whenever the delegate caches are cleared. Call-site holders compare against it, so
        // ClearCache still means what it says: a holder that resolved before the clear is stale and
        // resolves again. Without it a test calling ClearCache would keep using the very delegate it
        // was trying to discard, which is the coincidental pass CLAUDE.md section 4 warns about.
        private static int _cacheGeneration;

        // Cache statistics
        private static long _cacheHits;
        private static long _cacheMisses;
        private static readonly object _configLock = new();

        #region Configuration

        private static volatile bool _useLruCache;
        private static int _maxCacheSize = 1000;

        /// <summary>
        /// When true, uses LRU cache with bounded memory. When false (default), uses unbounded cache.
        /// Changing this setting clears all caches.
        /// </summary>
        public static bool UseLruCache
        {
            get => _useLruCache;
            set
            {
                lock (_configLock)
                {
                    if (_useLruCache != value)
                    {
                        _useLruCache = value;
                        ReinitializeCaches();
                    }
                }
            }
        }

        /// <summary>
        /// Maximum cache size when UseLruCache is enabled. Default: 1000.
        /// Changing this setting clears all caches if LRU is enabled.
        /// </summary>
        public static int MaxCacheSize
        {
            get => _maxCacheSize;
            set
            {
                lock (_configLock)
                {
                    if (_maxCacheSize != value)
                    {
                        _maxCacheSize = value > 0 ? value : 1000;
                        if (_useLruCache)
                        {
                            ReinitializeCaches();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// See <see cref="MaxDepth"/>.
        /// </summary>
        private static volatile int _maxDepth = DefaultMaxDepth;

        /// <summary>
        /// The depth past which the mapper checks every instance for a circular reference. Default:
        /// 32. A value below 1 is refused and the default is kept.
        /// </summary>
        /// <remarks>
        /// Not a limit on how deep a graph can be: one with no cycle in it maps whole, or throws
        /// <see cref="InvalidOperationException"/> where the thread's stack cannot hold it.
        /// </remarks>
        public static int MaxDepth
        {
            get => _maxDepth;
            set
            {
                _maxDepth = value > 0 ? value : DefaultMaxDepth;
                _levelsWithoutStackCheck = LevelsWithoutStackCheck(_maxDepth);
            }
        }

        private const int DefaultMaxDepth = 32;

        private static volatile int _levelsWithoutStackCheck = DefaultMaxDepth;

        /// <summary>How many levels are entered before each one asks what the stack has left.</summary>
        /// <remarks>
        /// Not <see cref="MaxDepth"/> itself: raised to a million, it put the stack check a million
        /// levels down and a 30,000 element chain killed the process.
        /// </remarks>
        internal static int LevelsWithoutStackCheck(int maxDepth) => Math.Min(maxDepth, DefaultMaxDepth);

        private static volatile int _maxObjectsPerCall = DefaultMaxObjectsPerCall;

        internal const int DefaultMaxObjectsPerCall = 1_000_000;

        private static volatile bool _preserveReferences;

        /// <summary>
        /// Off by default, which maps as 2.6.1 does. On, one call builds one destination object per
        /// source instance and destination type for a type that can reach its own type, and a
        /// reference back to an instance still being mapped holds that object instead of null.
        /// Read once when the outermost call starts.
        /// </summary>
        /// <remarks>
        /// The object is registered as soon as it is constructed, before its members are filled,
        /// so an order's customer is the customer's object, and that object's list of orders holds
        /// the order objects. Such an instance reached by two paths is one object, and a list of
        /// them reached twice is one destination list. An instance of a type that cannot reach its
        /// own type, such as a leaf holding only scalars, is copied on each path, as with the
        /// setting off. A destination built through its constructor
        /// does not exist while its arguments are mapped, so a reference back to it from there is
        /// null, and an object that leads to such a null is not handed to a later reference.
        /// Arrays, sets, dictionaries and other collections built from their items are shared
        /// once complete. A destination type with value equality, a record or a type that
        /// overrides <see cref="object.Equals(object)"/> or <see cref="object.GetHashCode"/>, is
        /// never shared and maps as with the setting off, because a cycle of such objects makes
        /// hashing or comparing them recurse until the process dies.
        ///
        /// The resulting graph has cycles. Hashing, comparing or serializing it is the caller's
        /// to handle: System.Text.Json needs <c>ReferenceHandler.Preserve</c> or
        /// <c>ReferenceHandler.IgnoreCycles</c>. The fluent mapper and the source generator's
        /// generated maps do not read this setting. <see cref="MapperFactory"/> has its own, on
        /// <see cref="MapperOptions.PreserveReferences"/>.
        /// </remarks>
        public static bool PreserveReferences
        {
            get => _preserveReferences;
            set => _preserveReferences = value;
        }

        // PreserveReferences as the outermost call on this thread read it when it started.
        [ThreadStatic]
        private static bool _preserving;

        /// <summary>
        /// The most units of work one call does before it throws: each object built, and each element
        /// of a collection with no object built for it. Default: 1,000,000. Zero or a
        /// negative value does not turn the limit off: it is refused and the default is kept. For
        /// no practical limit, set <see cref="int.MaxValue"/>.
        /// </summary>
        /// <remarks>
        /// A repeat on the current path is refused, but every other path is mapped, and a densely
        /// linked graph has far more paths than objects: twelve nodes that each list the others
        /// have over a billion, and thirty types that each lead twice to the next have a billion
        /// with no cycle at all. Without a limit such a graph ran until the process gave out. A
        /// call that reaches the limit throws <see cref="InvalidOperationException"/>.
        ///
        /// The limit is on units of work. Each destination object the call builds counts one,
        /// wherever it sits. An element of a collection the call builds element by element counts
        /// one only when no object is built for it: a null, a converted scalar, a refused repeat,
        /// or an item handed back as it is. The items of a list or lazy sequence passed to a list
        /// door count as they are read. A collection handed over whole costs nothing, and so does
        /// the plain root of a single map.
        ///
        /// One call is the outermost one and everything under it, whatever its types: every item
        /// of a collection passed in, every member of an object mapped onto an existing
        /// destination, and any map a getter or converter starts on the same thread. A
        /// <see cref="MapperFactory"/> instance also counts maps started on other threads or tasks
        /// under its call.
        ///
        /// The limit is recorded on the call before it is thrown. A fallback inside the mapper
        /// that would turn a failure into a default rethrows it, and the outermost call throws it
        /// on its way out even when a getter or a task's caller caught it, so a call over the
        /// limit never returns a partial result.
        ///
        /// A healthy map over a million objects reaches the default: a list of 1,000,000 plain
        /// items maps and one more throws, and 200,000 orders with five lines each cost 1,200,000,
        /// so about 166,000 such orders fit. Sharing multiplies: items that all point at one owner
        /// whose list holds them all need n(n + 1) copies, so about 1,000 such items reach the default. For such a
        /// graph raise the limit, or turn on <see cref="PreserveReferences"/>, under which the
        /// call builds each object once and the count also takes in each reference to an object
        /// already built.
        ///
        /// The limit does not bound a source-generated map. A declared pair costs one for its own
        /// object when the runtime reaches it, and nothing for what the generated code builds
        /// inside it; the generated extension method costs nothing.
        /// </remarks>
        public static int MaxObjectsPerCall
        {
            get => _maxObjectsPerCall;
            set => _maxObjectsPerCall = value > 0 ? value : DefaultMaxObjectsPerCall;
        }

        /// <summary>
        /// Logger for diagnostic output. Null disables logging.
        /// </summary>
        public static Action<string>? Logger { get; set; }

        /// <summary>
        /// Whether the dictionary entry point parses values whose runtime type does not match the
        /// destination property, for example the string "123" into an <c>int</c>. Default: false.
        /// </summary>
        /// <remarks>
        /// The documented rule is that a value of the wrong type is dropped rather than coerced. The
        /// object and property entry points always honoured it; the dictionary one did not, and ran
        /// <c>Convert.ChangeType</c> on anything <c>IConvertible</c>. The two doors therefore
        /// disagreed about what "wrong type" meant, and an attacker controlling a dictionary (a
        /// parsed form post, a document, a header bag) could push string payloads through
        /// conversions the object path rejects.
        ///
        /// Parsing is still available for callers who genuinely want it, because a dictionary of
        /// strings is the normal shape of a form post, but it is now a decision rather than a
        /// default. When enabled, parsing uses <see cref="CultureInfo.InvariantCulture"/>, so the
        /// same input maps to the same value in every region.
        ///
        /// Widening, enum and nullable conversions are not affected: those are lossless and apply on
        /// every entry point regardless of this setting.
        /// </remarks>
        public static bool CoerceDictionaryValues { get; set; }

        private static void ReinitializeCaches()
        {
            System.Threading.Interlocked.Increment(ref _cacheGeneration);
            _mapToCache.Clear();
            _mapCache.Clear();
            _excludingMapCache.Clear();
            _listLoopCache.Clear();
            _propertyCache.Clear();
            _readablePropertyCache.Clear();
            _writablePropertyCache.Clear();
            _constructorRuleCache.Clear();
            _needsDepthTrackingCache.Clear();
            _reusesCopiesCache.Clear();
            ResetTypedCaches();
            System.Threading.Interlocked.Exchange(ref _cacheHits, 0);
            System.Threading.Interlocked.Exchange(ref _cacheMisses, 0);

            if (_useLruCache)
            {
                _lruMapToCache = new LruCache<(Type, Type), Delegate>(_maxCacheSize);
                _lruMapCache = new LruCache<(Type, Type), Action<object, object>>(_maxCacheSize);
            }
            else
            {
                _lruMapToCache = null;
                _lruMapCache = null;
            }

            // Last, because the caches a registration writes into are the ones replaced above.
            // Re-applying before that wrote into the caches this method was about to discard.
            ReapplyGenerated();
        }

        #endregion

        #region Cache Management

        /// <summary>
        /// Clears all cached mapping delegates.
        /// </summary>
        public static void ClearCache()
        {
            lock (_configLock)
            {
                System.Threading.Interlocked.Increment(ref _cacheGeneration);
                _mapToCache.Clear();
                _mapCache.Clear();
                _excludingMapCache.Clear();
                _listLoopCache.Clear();
                _lruMapToCache?.Clear();
                _lruMapCache?.Clear();
                _propertyCache.Clear();
                _readablePropertyCache.Clear();
                _writablePropertyCache.Clear();
                _constructorRuleCache.Clear();
                _needsDepthTrackingCache.Clear();
                _reusesCopiesCache.Clear();
                ResetTypedCaches();
                ReapplyGenerated();
                System.Threading.Interlocked.Exchange(ref _cacheHits, 0);
                System.Threading.Interlocked.Exchange(ref _cacheMisses, 0);
            }
        }

        /// <summary>
        /// Gets information about the current cache state.
        /// </summary>
        public static MapperCacheInfo CacheInfo()
        {
            // Typed mappers count toward MapToEntries. They are compiled MapTo delegates held for
            // the lifetime of the process, so reporting a total that excluded them meant CacheInfo()
            // said 0 while delegates were cached, which is exactly when someone is looking at it.
            // Compiled list loops count here too. Mapping a collection used to cache the element
            // delegate as a side effect of mapping its first item, and this counter reported it.
            // The compiled loop does not call that path, so without this a collection map would
            // build and keep a delegate while the public counter said nothing had been cached.
            var typed = _typedCacheResetters.Count + CompiledListLoopCount();

            var lruMapTo = _lruMapToCache;
            var lruMap = _lruMapCache;
            if (_useLruCache && lruMapTo != null && lruMap != null)
            {
                return new MapperCacheInfo(
                    lruMapTo.Count + typed,
                    lruMap.Count,
                    System.Threading.Interlocked.Read(ref _cacheHits),
                    System.Threading.Interlocked.Read(ref _cacheMisses));
            }
            return new MapperCacheInfo(_mapToCache.Count + typed, _mapCache.Count);
        }

        /// <summary>
        /// Gets cached PropertyInfo array for a type.
        /// </summary>
        internal static PropertyInfo[] GetCachedProperties(Type type)
        {
            return _propertyCache.GetOrAdd(type, t =>
                t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.GetIndexParameters().Length == 0)
                    .ToArray());
        }

        /// <summary>
        /// Gets cached readable PropertyInfo array for a type (optimized for source types).
        /// </summary>
        /// <remarks>
        /// Readable means a public getter. This used to test <c>CanRead</c>, which is true for a
        /// private getter too, so <c>Secret { private get; set; }</c> was copied into the DTO on
        /// every lane: a member its own type says is not for reading.
        /// </remarks>
        internal static PropertyInfo[] GetCachedReadableProperties(Type type)
        {
            return _readablePropertyCache.GetOrAdd(type, t =>
            {
                var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                var count = 0;
                // Count first to avoid list allocation
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].GetIndexParameters().Length == 0 && props[i].GetGetMethod() != null)
                        count++;
                }
                var result = new PropertyInfo[count];
                var idx = 0;
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].GetIndexParameters().Length == 0 && props[i].GetGetMethod() != null)
                        result[idx++] = props[i];
                }
                return result;
            });
        }

        /// <summary>
        /// Gets cached writable PropertyInfo array for a type (optimized for destination types).
        /// </summary>
        internal static PropertyInfo[] GetCachedWritableProperties(Type type)
        {
            return _writablePropertyCache.GetOrAdd(type, t =>
            {
                var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                var count = 0;
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].GetIndexParameters().Length == 0 && props[i].CanWrite)
                        count++;
                }
                var result = new PropertyInfo[count];
                var idx = 0;
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].GetIndexParameters().Length == 0 && props[i].CanWrite)
                        result[idx++] = props[i];
                }
                return result;
            });
        }

        #endregion

        #region Validation

        /// <summary>
        /// Validates that all destination properties can be mapped from source.
        /// Throws if unmapped properties exist.
        /// </summary>
        public static void AssertMappingValid<TSource, TDest>()
        {
            var unmapped = GetUnmappedProperties<TSource, TDest>();
            if (unmapped.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Unmapped properties on {typeof(TDest).Name} from {typeof(TSource).Name}: {string.Join(", ", unmapped)}");
            }
        }

        /// <summary>
        /// Gets list of destination properties that cannot be mapped from source.
        /// </summary>
        public static List<string> GetUnmappedProperties<TSource, TDest>()
        {
            // Asks the mapper's own per-member decision rather than keeping matching rules here. The
            // rules kept here drifted twice: flattening stopped at one level, so a deep
            // OuterMiddleLeafIso the mapper filled was reported unmapped, and a name match was
            // enough, so a long into an int the mapper dropped was reported mapped.
            var unmapped = new List<string>();
            var bound = GetBoundMembers(typeof(TSource), typeof(TDest));

            foreach (var destProp in GetCachedWritableProperties(typeof(TDest)))
            {
                if (destProp.GetCustomAttribute<IgnoreMapAttribute>() != null) continue;
                if (bound.ContainsKey(destProp.Name)) continue;

                unmapped.Add(destProp.Name);
            }
            return unmapped;
        }

        #endregion

        #region Depth Tracking (Cycle Detection)

        /// <summary>Source instances on the current mapping path, tracked only past the ceiling.</summary>
        /// <remarks>
        /// Allocated lazily and reused for the lifetime of the thread, so a map that never exceeds
        /// <see cref="MaxDepth"/> never touches it. That keeps the warm path allocating nothing
        /// beyond the destination, which section 5 of the working agreement treats as a correctness
        /// property rather than a preference.
        ///
        /// Kept with what the instance is mapped for. By instance alone, one that a getter mapped
        /// into a second type came back null past <see cref="MaxDepth"/> and mapped above it.
        /// </remarks>
        [ThreadStatic]
        private static HashSet<PathStep>? _onPath;

        /// <summary>The scope of a level entered with nothing but its instance.</summary>
        private static readonly object AnyScope = new();

        /// <summary>
        /// What a list is on the path for while its items are mapped. Never the scope of the map
        /// that built the list, which has the same source and is one level up.
        /// </summary>
        private static class ItemsOf<TDest>
        {
            internal static readonly object Scope = new();
        }

        /// <summary>Enters one level of mapping for an instance, whatever it is mapped for.</summary>
        internal static bool IncrementDepth(object source) => IncrementDepth(source, AnyScope);

        /// <summary>
        /// Enters one level of mapping, or refuses when the graph genuinely loops back on itself.
        /// </summary>
        /// <remarks>
        /// A counter alone cannot tell a cycle from a deep graph, and treating them the same lost
        /// real data: a two hundred element chain with no cycle in it came back holding thirty two
        /// elements, silently, because the counter reached <see cref="MaxDepth"/> and gave up. Both
        /// source generators return all two hundred.
        ///
        /// So the counter now decides only when to start checking. Below the ceiling nothing is
        /// tracked and nothing is allocated, which is the common case and the measured one. At the
        /// ceiling the source instances on the current path start being recorded, and mapping stops
        /// on a genuine repeat rather than on an arbitrary number. A cycle repeats within one loop of
        /// itself so it still terminates promptly, and a long chain never repeats so it completes,
        /// or throws <see cref="GraphTooDeepException"/> where the thread's stack cannot hold it.
        /// </remarks>
        internal static bool IncrementDepth(object source, object scope)
        {
            // OPTIMIZATION: ThreadStatic access is much faster than AsyncLocal
            if (_mappingDepth < _levelsWithoutStackCheck)
            {
                _mappingDepth++;
                return true;
            }

            return IncrementDepthChecked(source, scope);
        }

        /// <summary>Enters one level for all the items of a list.</summary>
        private static bool EnterItems<TDest>(object source)
        {
            // Its own test, because reaching the scope costs a generic lookup on every list.
            if (_mappingDepth < _levelsWithoutStackCheck)
            {
                _mappingDepth++;
                return true;
            }

            return IncrementDepthChecked(source, ItemsOf<TDest>.Scope);
        }

        private static void LeaveItems<TDest>(object source)
        {
            if (_mappingDepth > MaxDepth) DecrementDepth(source, ItemsOf<TDest>.Scope);
            else LeaveLevel();
        }

        // Out of line, so its locals are not in the frame of every level of a deep graph.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool IncrementDepthChecked(object source, object scope)
        {
            if (_mappingDepth >= MaxDepth)
            {
                var path = _onPath ??= new HashSet<PathStep>(PathStepIdentity.Instance);
                var step = new PathStep(source, scope);

                if (!path.Add(step))
                {
                    Logger?.Invoke("[Mapsicle] Circular reference reached, the same instance is already being mapped");
                    return false;
                }

                if (!HasStackHeadroom())
                {
                    path.Remove(step);
                    throw TooDeep();
                }
            }
            else
            {
                RequireStack();
            }

            _mappingDepth++;
            return true;
        }

        /// <summary>
        /// Skips the unoptimized code a method starts with, for the methods every level of a graph
        /// goes through.
        /// </summary>
        /// <remarks>
        /// That code has frames about three times the size, and a process runs it until a method
        /// has been called often enough and a delay has passed. A graph that mapped in a warm
        /// process threw on the first request after a start. The value is
        /// MethodImplOptions.AggressiveOptimization, which netstandard2.0 has no name for.
        /// </remarks>
        internal const System.Runtime.CompilerServices.MethodImplOptions OptimizedFromTheFirstCall =
            (System.Runtime.CompilerServices.MethodImplOptions)512;

        /// <summary>
        /// Throws when the thread's stack is nearly used up, instead of going on into an overflow
        /// or leaving out what is below.
        /// </summary>
        /// <remarks>
        /// A StackOverflowException cannot be caught, so one linked request body killed the
        /// process. What the thread has left is the only real limit. A fixed one of 10,000 levels
        /// stood beside it and cut a chain short on a thread with room for all of it.
        /// </remarks>
        internal static void RequireStack()
        {
            if (!HasStackHeadroom()) throw TooDeep();
        }

        /// <summary>Records that the graph is too deep for this thread's call, for the caller to throw.</summary>
        private static Exception TooDeep()
        {
            var hit = new GraphTooDeepException(_mappingDepth);
            if (_callHeld) _limitHit = hit;
            return hit;
        }

        /// <summary>A source instance and what it is being mapped for.</summary>
        /// <remarks>
        /// The core gives the destination type. The fluent mapper gives the plan of the pair, so a
        /// step of its own never collides with the one the core takes for the same pair.
        /// </remarks>
        private readonly struct PathStep
        {
            internal readonly object Source;
            internal readonly object Scope;

            internal PathStep(object source, object scope)
            {
                Source = source;
                Scope = scope;
            }
        }

        private sealed class PathStepIdentity : IEqualityComparer<PathStep>
        {
            internal static readonly PathStepIdentity Instance = new();

            public bool Equals(PathStep x, PathStep y) =>
                ReferenceEquals(x.Source, y.Source) && ReferenceEquals(x.Scope, y.Scope);

            public int GetHashCode(PathStep step) =>
                System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(step.Source)
                ^ System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(step.Scope);
        }

        /// <summary>Instances of types that can reach themselves, on the current path at any depth.</summary>
        /// <remarks>
        /// Reused for the lifetime of the thread like <see cref="_onPath"/>, so a warm map allocates
        /// nothing for it. Keyed with what the instance is mapped for, because a resolver may map
        /// the instance it was handed into something else, and that is not a cycle.
        /// </remarks>
        [ThreadStatic]
        private static Dictionary<PathStep, long>? _stepsOnPath;

        /// <summary>
        /// Enters one level for an instance whose type may lead back to itself.
        /// </summary>
        /// <remarks>
        /// When <paramref name="checksInstances"/> is set the instance is refused as soon as it is
        /// already being mapped for the same <paramref name="scope"/> further up, whatever the
        /// depth. A type that cannot reach itself takes the plain counter and touches no set.
        /// </remarks>
        internal static bool IncrementDepth(object source, object scope, bool checksInstances) =>
            IncrementDepth(source, scope, checksInstances, counts: true);

        /// <summary>Enters one level for a mapper built on this one, counting the object it builds.</summary>
        internal static bool IncrementDepthCounted(object source)
        {
            var entered = IncrementDepth(source);
            if (entered) ChargeBuilt();
            return entered;
        }

        /// <summary>
        /// Enters one level. An object of a type that cannot reach its own type is counted unless
        /// <paramref name="counts"/> is false, which is for a type with no nested object at all.
        /// </summary>
        internal static bool IncrementDepth(object source, object scope, bool checksInstances, bool counts)
        {
            if (!checksInstances) return IncrementDepth(source, scope);

            var steps = _stepsOnPath ??= new Dictionary<PathStep, long>(PathStepIdentity.Instance);
            var step = new PathStep(source, scope);

            if (steps.TryGetValue(step, out var started))
            {
                // Only an instance with no copy yet reaches here: one built through its
                // constructor, still building its arguments. Its reference stays null, and only
                // the copies still being filled above it are reused after this.
                if (_preserving) Refused(started);
                Logger?.Invoke("[Mapsicle] Circular reference reached, the same instance is already being mapped");
                return false;
            }

            // After the repeat check, which builds nothing and so costs nothing. Nothing is on the
            // path yet, so a call stopped here leaves it as it was.
            if (_objectsInCall >= MaxObjectsPerCall) throw Trip();

            // The step is this instance's cycle check, so only the stack is asked here.
            if (_mappingDepth >= _levelsWithoutStackCheck) RequireStack();
            steps.Add(step, ++_tick);
            _mappingDepth++;
            return true;
        }

        // Objects built by this thread's outermost call so far. Back to zero when that call
        // ends: depth returns to zero with no call held.
        [ThreadStatic]
        private static int _objectsInCall;

        // Set by a door whose items or members each start at depth zero, a list or a map onto an
        // existing destination, so they share one count instead of one each.
        [ThreadStatic]
        private static bool _callHeld;

        // The limit, once this thread's outermost call has reached it. Set before it is thrown, so
        // a catch that would turn a failure into a default rethrows it instead, whatever wraps it,
        // and the outermost call throws it on the way out even if something swallowed it.
        [ThreadStatic]
        private static CallStoppedException? _limitHit;

        // One destination object per source instance and destination type in this thread's
        // outermost call, for types whose copies are reused. Registered as soon as it is
        // constructed, before its members are filled, so a reference back to an instance still
        // being mapped gets the object being filled. Emptied when the call ends, thrown or not; a
        // small one is kept for the thread's next call so a warm map allocates nothing for it.
        [ThreadStatic]
        private static Dictionary<PathStep, Copy>? _copies;

        // A copy and the tick it was registered at.
        private readonly struct Copy
        {
            internal readonly object Value;
            internal readonly long Tick;

            internal Copy(object value, long tick)
            {
                Value = value;
                Tick = tick;
            }
        }

        // Disjoint (From, To] ranges of void ticks, in order: a copy stamped inside one may lead
        // to a reference refused while its instance was building its constructor arguments, or
        // to an object an exception left half-filled. Never handed out again.
        [ThreadStatic]
        private static List<(long From, long To)>? _voided;

        private const int CopiesKeptBetweenCalls = 1024;

        // A clock for this thread: each instance entered, copy registered and range voided takes
        // the next tick. Only compared, never reset, so a tick from an earlier call is always
        // older than anything in this one.
        [ThreadStatic]
        private static long _tick;

        // The tick of the last reference refused because its instance was still being built.
        [ThreadStatic]
        private static long _lastRefusal;

        /// <summary>Off, a source collection is mapped again wherever it appears. For tests.</summary>
        internal static bool SharesCollections { get; set; } = true;

        /// <summary>
        /// Whether an instance of this type has one copy per call: a class, a collection
        /// included, that can reach its own type. A value type is copied by value anyway and a
        /// string is never a node.
        /// </summary>
        internal static bool ReusesCopies(Type type) => _reusesCopiesCache.GetOrAdd(type, ComputeReusesCopies);

        private static bool ComputeReusesCopies(Type type) =>
            !type.IsValueType
            && type != typeof(string)
            && (CanReachItself(type) || (IsCollection(type) && PropertyConversion.ElementTypeOf(type) is { } element && CanReachItself(element)));

        private static bool IsCollection(Type type) =>
            type != typeof(string) && typeof(System.Collections.IEnumerable).IsAssignableFrom(type);

        /// <summary>
        /// Maps a source collection whose elements can reach their own type, which needs no depth
        /// of its own: one destination collection per source collection and destination type in
        /// the call, a list registered before it is filled, anything else once it is complete.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
        internal static T? MapShared<T>(object source, Type destination, Func<object, T> map)
        {
            if (Reused(source, destination) is { } copy) return (T)copy;
            if (!IncrementDepth(source, destination, true)) return default;
            try
            {
                return Kept(source, destination, EndsStretch() ? RunStretch(map, source) : map(source));
            }
            finally
            {
                DecrementDepth(source, destination, true);
            }
        }

        /// <summary>
        /// Whether the core shares the copies of this pair under PreserveReferences. A pair the
        /// source generator registered maps without the setting, so it is not shared.
        /// </summary>
        internal static bool Reuses(Type source, Type destination) =>
            SharesPair(source, destination) && !_generatedPairs.ContainsKey((source, destination));

        /// <summary>Whether the copies of this pair can be shared, by the core or a factory.</summary>
        internal static bool SharesPair(Type source, Type destination) =>
            !destination.IsValueType
            && ReusesCopies(source)
            && (SharesCollections || !typeof(System.Collections.IEnumerable).IsAssignableFrom(source))
            && !HasValueEquality(destination);

        private static readonly ConcurrentDictionary<Type, bool> _valueEqualityCache = new();

        /// <summary>
        /// Whether the type defines its own equality, as a record does. A cycle of such objects
        /// makes their hash code or Equals recurse until the stack runs out, which no catch can
        /// stop, so the mapper never builds one: these are not shared.
        /// </summary>
        internal static bool HasValueEquality(Type type) => _valueEqualityCache.GetOrAdd(type, static t =>
            t != typeof(object)
            && (t.GetMethod(nameof(object.GetHashCode), Type.EmptyTypes)?.DeclaringType != typeof(object)
                || t.GetMethod(nameof(object.Equals), new[] { typeof(object) })?.DeclaringType != typeof(object)));

        /// <summary>
        /// The copy this call already has of the instance for the destination type, finished or
        /// still being filled, or null. A hit is work too, so it is counted against the limit.
        /// </summary>
        /// <remarks>
        /// Out of line and with no out parameter: it is asked once per level of a deep graph, and
        /// what it needs would otherwise sit in that level's frame and cut a long chain short.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static object? Reused(object source, Type destination)
        {
            var key = new PathStep(source, destination);
            if (_copies is not { Count: > 0 } copies || !copies.TryGetValue(key, out var found)) return null;
            if (IsVoid(found.Tick))
            {
                copies.Remove(key);
                return null;
            }

            if (_objectsInCall >= MaxObjectsPerCall) throw Trip();
            _objectsInCall++;
            return found.Value;
        }

        // A step's start tick once its map has returned. A step that comes off the path still
        // holding its tick was left by an exception.
        private const long Finished = 0;

        /// <summary>
        /// The map of an instance returned: keeps a copy it did not register when constructed,
        /// such as an array, and marks its step finished.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static T? Kept<T>(object source, Type destination, T? mapped, Type? declared = null)
        {
            var step = new PathStep(source, destination);
            if (_stepsOnPath is { } steps && steps.TryGetValue(step, out var started) && started != Finished)
            {
                // A typed map of an instance of a derived type maps only the declared members, so
                // its copy is not the one the instance's own type would give: not kept.
                var type = source.GetType();
                if ((declared is null || declared == type) && Reuses(type, destination)) Keep(source, destination, mapped, started);
                steps[step] = Finished;
            }

            return mapped;
        }

        /// <summary>
        /// Called by a compiled map right after it constructs the destination, before it fills
        /// a member. Does nothing unless this map is the instance's own entry on the path.
        /// </summary>
        internal static void RegisterCopy(object source, Type destination, object copy)
        {
            if (!_preserving) return;
            if (_stepsOnPath is { } steps && steps.TryGetValue(new PathStep(source, destination), out var started))
            {
                Keep(source, destination, copy, started);
            }
        }

        /// <summary>
        /// Keeps a copy for the rest of the call, unless a reference was refused since the
        /// instance started: then a copy under it may hold a null, and it is good for its own
        /// path only. Built through its constructor, the instance was not there to be referred to.
        /// </summary>
        internal static void Keep(object source, Type destination, object? copy, long started)
        {
            if (copy is null || _lastRefusal > started || HasValueEquality(copy.GetType())) return;
            var copies = _copies ??= new Dictionary<PathStep, Copy>(PathStepIdentity.Instance);
            var key = new PathStep(source, destination);
            if (!copies.TryGetValue(key, out var present) || IsVoid(present.Tick)) copies[key] = new Copy(copy, ++_tick);
        }

        /// <summary>
        /// Registers a list as soon as it is made. The list a door was handed is the call's root,
        /// which no step on the path stands for, so it is kept directly.
        /// </summary>
        private static void RegisterList(object source, Type destination, object list, bool nested)
        {
            if (!_preserving) return;
            if (nested) RegisterCopy(source, destination, list);
            else if (Reuses(source.GetType(), destination)) Keep(source, destination, list, _tick);
        }

        /// <summary>
        /// The destination a door was handed is the source's copy for the call, under its own type
        /// and the declared one, which is the type its members were planned for.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void KeepRoot(object source, object destination, Type declared)
        {
            var type = destination.GetType();
            if (!Reuses(source.GetType(), type)) return;
            Keep(source, type, destination, _tick);
            if (declared != type && Reuses(source.GetType(), declared)) Keep(source, declared, destination, _tick);
        }

        // The source a typed door was handed when it is of a type derived from the declared one.
        [ThreadStatic]
        private static object? _derivedRoot;

        /// <summary>
        /// A typed map of a derived instance registers no copy, its members being the declared
        /// ones. The call's own root is the exception: a reference back to it gets it, not null.
        /// </summary>
        internal static void RegisterDerivedRoot(object source, Type destination, object copy)
        {
            if (ReferenceEquals(source, _derivedRoot)) RegisterCopy(source, destination, copy);
        }

        /// <summary>A reference refused while its instance was being built through its constructor.</summary>
        private static void Refused(long started)
        {
            _lastRefusal = ++_tick;
            VoidSince(started);
        }

        /// <summary>
        /// Voids every tick after this one up to now. One range, merged with the ones it overlaps,
        /// so it never scans the copies: each range is merged away at most once.
        /// </summary>
        private static void VoidSince(long after)
        {
            var to = ++_tick;
            var voided = _voided ??= new List<(long From, long To)>();
            while (voided.Count > 0 && voided[voided.Count - 1].To >= after)
            {
                after = Math.Min(after, voided[voided.Count - 1].From);
                voided.RemoveAt(voided.Count - 1);
            }

            voided.Add((after, to));
        }

        private static bool IsVoid(long tick)
        {
            var voided = _voided;
            if (voided is null) return false;
            int low = 0, high = voided.Count - 1;
            while (low <= high)
            {
                var middle = (low + high) / 2;
                var range = voided[middle];
                if (tick <= range.From) high = middle - 1;
                else if (tick > range.To) low = middle + 1;
                else return true;
            }

            return false;
        }

        /// <summary>
        /// Counts one element of a collection the mapper builds element by element that has no
        /// object built for it, such as a null or a converted scalar, or throws the limit instead.
        /// A collection handed over whole is not built here and costs nothing.
        /// </summary>
        internal static void ChargeElement()
        {
            if (!_callHeld && _mappingDepth == 0) return;
            if (_objectsInCall >= MaxObjectsPerCall) throw Trip();
            _objectsInCall++;
        }

        /// <summary>The count before an element is mapped, for <see cref="ChargeUnbuilt"/>.</summary>
        internal static int ChargeMark => _objectsInCall;

        /// <summary>
        /// Counts an element its map counted nothing for: a converted scalar, or an item handed
        /// back as it is. An element whose object was built, or reused, was counted then, so one
        /// object costs one wherever it sits. Counted as each element is mapped, so a lazy source
        /// stops at the limit.
        /// </summary>
        internal static void ChargeUnbuilt(int mark)
        {
            if (_objectsInCall == mark) ChargeElement();
        }

        /// <summary>
        /// Counts the elements of a list together before the loop builds them, which each cost at
        /// least one. Counting them one at a time made a hundred element list 12 percent slower.
        /// </summary>
        /// <returns>
        /// False when that would pass the limit, or the count is not a plain sum here. The loop then
        /// counts each element as it comes, so the limit is reached at the same element as ever.
        /// </returns>
        private static bool ChargeTogether(int count)
        {
            if ((!_callHeld && _mappingDepth == 0) || _freeCount > 0) return false;
            var charged = (long)_objectsInCall + count;
            if (charged > MaxObjectsPerCall) return false;
            _objectsInCall = (int)charged;
            return true;
        }

        /// <summary>Takes back what <see cref="ChargeTogether"/> counted for elements never reached, after one failed.</summary>
        private static void ReturnCharge(int unreached) => _objectsInCall -= unreached;

        /// <summary>Maps an element the compiled list loop cannot inline, counting it if nothing was.</summary>
        private static TDest? MapUnbuiltElement<TDest>(object item, bool charged)
        {
            if (charged) _objectsInCall--;
            var mark = _objectsInCall;
            var mapped = MapTo<TDest>(item);
            if (_objectsInCall == mark) ChargeElement();
            return mapped;
        }

        private static void ForgetCopies()
        {
            _voided?.Clear();
            if (_copies is not { Count: > 0 } copies) return;
            if (copies.Count > CopiesKeptBetweenCalls) _copies = null;
            else copies.Clear();
        }

        /// <summary>
        /// Rewrites the construction of the destination in a compiled map so the object is
        /// registered as the call's copy right after it is constructed and before any member is
        /// filled. An object built through a constructor with arguments is registered after the
        /// constructor returns; its settable members are filled after that.
        /// </summary>
        internal static Expression RegisteringCopy(Expression body, Expression source, Type destination, Func<Expression, Expression> register)
        {
            var rewriter = new RegisterRewriter(destination, register);
            return rewriter.Visit(body)!;
        }

        private sealed class RegisterRewriter : ExpressionVisitor
        {
            private readonly Type _destination;
            private readonly Func<Expression, Expression> _register;
            private bool _done;

            internal RegisterRewriter(Type destination, Func<Expression, Expression> register)
            {
                _destination = destination;
                _register = register;
            }

            public override Expression? Visit(Expression? node) => _done ? node : base.Visit(node);

            protected override Expression VisitMemberInit(MemberInitExpression node)
            {
                if (node.Type != _destination) return base.VisitMemberInit(node);
                _done = true;

                var built = Expression.Variable(_destination, "built");
                var body = new List<Expression> { Expression.Assign(built, node.NewExpression), _register(built) };
                foreach (var binding in node.Bindings) AddBinding(body, built, binding);
                body.Add(built);
                return Expression.Block(_destination, new[] { built }, body);
            }

            protected override Expression VisitNew(NewExpression node)
            {
                if (node.Type != _destination) return base.VisitNew(node);
                _done = true;

                var built = Expression.Variable(_destination, "built");
                return Expression.Block(_destination, new[] { built }, Expression.Assign(built, node), _register(built), built);
            }

            private static void AddBinding(List<Expression> body, Expression target, MemberBinding binding)
            {
                var member = Expression.MakeMemberAccess(target, binding.Member);
                switch (binding)
                {
                    case MemberAssignment assignment:
                        body.Add(Expression.Assign(member, assignment.Expression));
                        break;
                    case MemberListBinding list:
                        foreach (var initializer in list.Initializers) body.Add(Expression.Call(member, initializer.AddMethod, initializer.Arguments));
                        break;
                    case MemberMemberBinding nested:
                        foreach (var inner in nested.Bindings) AddBinding(body, member, inner);
                        break;
                }
            }
        }

        private static readonly MethodInfo RegisterCopyMethod =
            typeof(Mapper).GetMethod(nameof(RegisterCopy), BindingFlags.NonPublic | BindingFlags.Static)!;

        private static readonly MethodInfo RegisterDerivedRootMethod =
            typeof(Mapper).GetMethod(nameof(RegisterDerivedRoot), BindingFlags.NonPublic | BindingFlags.Static)!;

        /// <summary>The core's register call, for a map of this pair whose copies are reused.</summary>
        private static Expression WithCopyRegistered(Expression body, Expression sourceAsObject, Type sourceType, Type destType)
        {
            if (!Reuses(sourceType, destType)) return body;
            return RegisteringCopy(body, sourceAsObject, destType, built =>
            {
                Expression register = Expression.Call(
                    RegisterCopyMethod,
                    Expression.Convert(sourceAsObject, typeof(object)),
                    Expression.Constant(destType, typeof(Type)),
                    Expression.Convert(built, typeof(object)));

                // A typed map is compiled for the declared type and maps a derived instance by the
                // declared members only, which is not the copy the instance's own type would give.
                if (sourceAsObject.Type == typeof(object) || sourceType.IsSealed) return register;
                return Expression.IfThenElse(
                    Expression.Equal(
                        Expression.Call(Expression.Convert(sourceAsObject, typeof(object)), typeof(object).GetMethod(nameof(GetType))!),
                        Expression.Constant(sourceType, typeof(Type))),
                    register,
                    Expression.Call(
                        RegisterDerivedRootMethod,
                        Expression.Convert(sourceAsObject, typeof(object)),
                        Expression.Constant(destType, typeof(Type)),
                        Expression.Convert(built, typeof(object))));
            });
        }

        /// <summary>
        /// Holds one count for the outermost call, whatever it maps: each door holds it, so
        /// nothing below a door, a list item or a member of any shape, starts a count of its own.
        /// </summary>
        /// <returns>Whether this call is the one holding it, and so must release it.</returns>
        // The limit reached by the other mapper on this thread, a factory call's under a static
        // call or the static call's under a factory call, so the outer one throws it on its way
        // out even when a getter between them swallowed it.
        [ThreadStatic]
        private static CallStoppedException? _tripForCall;

        [ThreadStatic]
        private static CallStoppedException? _tripForFactory;

        [ThreadStatic]
        private static int _factoryCallsOpen;

        /// <summary>A factory call opened on this thread.</summary>
        internal static void FactoryCallOpened() => _factoryCallsOpen++;

        /// <summary>
        /// A factory call opened on this thread closed: the limit a static call under it reached,
        /// if one did, for the factory to throw.
        /// </summary>
        internal static CallStoppedException? FactoryCallClosed()
        {
            if (--_factoryCallsOpen < 0) _factoryCallsOpen = 0;
            var trip = _tripForFactory;
            if (trip != null && _factoryCallsOpen == 0) _tripForFactory = null;
            return trip;
        }

        /// <summary>A factory call reached its limit: a static call open on this thread throws it too.</summary>
        internal static void FactoryTripped(CallStoppedException hit)
        {
            if (_callHeld) _tripForCall ??= hit;
        }

        internal static bool HoldCall()
        {
            if (_callHeld) return false;
            _callHeld = true;
            _objectsInCall = 0;
            _limitHit = null;
            _tripForCall = null;
            _preserving = _preserveReferences;
            return true;
        }

        /// <summary>
        /// Holds the call for the fluent mapper and the doors built on it, which do not read
        /// PreserveReferences. Inside a call already open, the setting is off until
        /// <see cref="ReleaseFluentCall"/>: the count is still the outer call's, and the copies
        /// the outer call kept stay for it, unread and untouched.
        /// </summary>
        internal static bool HoldFluentCall(out bool preserving)
        {
            preserving = _preserving;
            var held = HoldCall();

            // A converter or a ConstructUsing that maps comes back in through a door and is counted
            // nowhere else, so a long chain through one ran until the stack was gone.
            if (!held) RequireStack();
            _preserving = false;

            // A fluent map builds its own root, so all of it is counted: it marks nothing free.
            return held;
        }

        /// <summary>Ends what <see cref="HoldFluentCall"/> started, and puts the outer call's rule back.</summary>
        internal static void ReleaseFluentCall(bool held, bool preserving)
        {
            if (held) ReleaseCall();
            else _preserving = preserving;
        }

        /// <summary>Ends the outermost call, and throws the limit if it was reached in it.</summary>
        internal static void ReleaseCall()
        {
            var hit = _limitHit ?? _tripForCall;
            if (hit != null && _factoryCallsOpen > 0) _tripForFactory ??= hit;
            _callHeld = false;
            _objectsInCall = 0;
            _limitHit = null;
            _tripForCall = null;
            _derivedRoot = null;
            _freeCount = 0;
            if (_preserving) ForgetCopies();
            _preserving = false;
            if (hit != null) ExceptionDispatchInfo.Capture(hit).Throw();
        }

        /// <summary>
        /// For every catch that could turn a mapping failure into a default: rethrows the limit
        /// if this thread's call has reached it, or a factory call under it did, or if the caught
        /// exception carries it anywhere in its inner exceptions, a reflection or task wrapper
        /// included.
        /// </summary>
        internal static void ThrowIfLimitHit(Exception? caught = null)
        {
            if ((_limitHit ?? _tripForCall ?? FindLimit(caught, 0)) is { } hit) ExceptionDispatchInfo.Capture(hit).Throw();
        }

        /// <summary>
        /// Whether this thread's call has been stopped, by the exception caught or before it. For
        /// the filter of a catch that turns a failure into a default.
        /// </summary>
        /// <remarks>
        /// A filter, not a rethrow from the catch, which starts the search over at every level. A
        /// tree of sets has one such catch a level, and one 3,500 levels deep took more than a
        /// minute to throw where the filter takes under two seconds.
        /// </remarks>
        internal static bool StopsCall(Exception caught) => (_limitHit ?? _tripForCall ?? FindLimit(caught, 0)) != null;

        /// <summary>The limit exception in an exception or its inner ones, if it is there.</summary>
        internal static CallStoppedException? FindLimit(Exception? exception, int depth)
        {
            // Bounded: an exception chain is data a caller can build, and a cycle in it is possible.
            if (exception is null || depth > 16) return null;
            if (exception is CallStoppedException limit) return limit;
            if (exception is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    if (FindLimit(inner, depth + 1) is { } found) return found;
                }

                return null;
            }

            return FindLimit(exception.InnerException, depth + 1);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static T? MapToHeld<T>(object source)
        {
            HoldCall();
            try
            {
                KeepDoorSource(source);
                return MapTo<T>(source);
            }
            finally
            {
                ReleaseCall();
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static TDest? MapToHeld<TSource, TDest>(TSource source)
        {
            HoldCall();
            try
            {
                if (_preserving && source!.GetType() != typeof(TSource)) _derivedRoot = source;
                KeepDoorSource(source!);
                return MapTo<TSource, TDest>(source);
            }
            finally
            {
                ReleaseCall();
            }
        }

        internal static MaxObjectsPerCallException TooManyObjects(int limit, bool preserving = false) => new(preserving
            ? $"[Mapsicle] One call reached the MaxObjectsPerCall limit of {limit:N0}: each object built, each " +
              "element of a collection with no object built for it, such as a converted scalar, and each " +
              "reference to an object already built counts one, with PreserveReferences on. " +
              "If the graph is meant to be this large, raise Mapper.MaxObjectsPerCall, or " +
              "MapperOptions.MaxObjectsPerCall for a MapperFactory mapper."
            : $"[Mapsicle] One call reached the MaxObjectsPerCall limit of {limit:N0}: each object built counts " +
              "one, and so does each element of a collection with no object built for it, such as a converted " +
              "scalar. A map over a million objects reaches it, and " +
              "so does a densely linked graph, where each path is a copy. Either raise Mapper.MaxObjectsPerCall, or " +
              "MapperOptions.MaxObjectsPerCall for a MapperFactory mapper, or turn on PreserveReferences " +
              "where the graph shares instances, to build each source object once.");

        /// <summary>
        /// Counts one destination object about to be built, or throws the limit instead. Every
        /// construction calls it first, so no path builds without counting. The plain root a
        /// single door is handed is the caller's and is not counted: the door says so just
        /// before it is built.
        /// </summary>
        internal static void ChargeBuilt()
        {
            // First, so a map that holds no call reads no more than this. A free token is only
            // ever given inside a held call.
            if (!_callHeld && _mappingDepth == 0) return;
            if (_freeCount > 0)
            {
                _freeCount--;
                return;
            }

            if (_objectsInCall >= MaxObjectsPerCall) throw Trip();
            _objectsInCall++;
        }

        // Set to one when the object about to be built is the plain root a single door was handed.
        [ThreadStatic]
        private static int _freeCount;

        private static readonly ConcurrentDictionary<Type, bool> _plainTypes = new();

        /// <summary>Whether a type holds no collection and no object, so mapping it builds one object.</summary>
        internal static bool IsPlainType(Type type) =>
            _plainTypes.GetOrAdd(type, static t => !IsCollection(t) && !HasNestedComplexTypes(t));

        /// <summary>
        /// Whether a map into <typeparamref name="T"/> builds that object and nothing else: it is
        /// no collection, and every public field, property and constructor parameter it has is a
        /// scalar, which are all the mapper writes. The single doors hold the call for such a map
        /// with less work: see <see cref="MapIntoScalars"/>.
        /// </summary>
        private static class ScalarsOnly<T>
        {
            internal static readonly bool Is = HoldsScalarsOnly(typeof(T));

            // The last source type mapped into T, and whether it is plain, so a warm map asks no dictionary.
            internal static SourceKind? Last;
        }

        private sealed class SourceKind
        {
            internal readonly Type Type;
            internal readonly bool Plain;

            internal SourceKind(Type type, bool plain)
            {
                Type = type;
                Plain = plain;
            }
        }

        /// <summary>
        /// A single door's map into scalars. It holds the call as any door does, so a map a getter
        /// starts shares its count and its depth, but sets only what this map can change: on a
        /// call not held, the rest of the call's state is already clear, and on a flat DTO the
        /// writes <see cref="HoldCall"/> and <see cref="ReleaseCall"/> make were most of its cost.
        /// </summary>
        private static TDest MapIntoScalars<TSource, TDest>(TSource source, Func<TSource, TDest> map)
        {
            _callHeld = true;
            var type = source!.GetType();
            var last = ScalarsOnly<TDest>.Last;
            if (last is null || last.Type != type) ScalarsOnly<TDest>.Last = last = new SourceKind(type, IsPlainType(type));
            if (last.Plain) _freeCount = 1;
            try
            {
                return map(source);
            }
            finally
            {
                if (_limitHit is null && _tripForCall is null)
                {
                    _callHeld = false;
                    _objectsInCall = 0;
                    _freeCount = 0;
                }
                else
                {
                    ReleaseCall();
                }
            }
        }

        private static bool HoldsScalarsOnly(Type type)
        {
            if (type.IsInterface || type.IsAbstract || type == typeof(object) || IsCollection(type)) return false;
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!IsScalar(field.FieldType)) return false;
            }

            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (!IsScalar(property.PropertyType)) return false;
            }

            foreach (var constructor in type.GetConstructors())
            {
                foreach (var parameter in constructor.GetParameters())
                {
                    if (!IsScalar(parameter.ParameterType)) return false;
                }
            }

            return true;
        }

        internal static bool IsScalar(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
                || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan)
                || type == typeof(Guid);
        }

        /// <summary>
        /// For a single door built on this one, such as the fluent mapper: the object it was
        /// handed is the caller's own when it is plain, and is not counted.
        /// </summary>
        internal static void HandedIn(bool held, object? source)
        {
            if (held && source is not null) _freeCount = IsPlainType(source.GetType()) ? 1 : 0;
        }

        /// <summary>A single door's plain root is the caller's own and is not counted.</summary>
        private static void KeepDoorSource(object source)
        {
            if (IsPlainType(source.GetType())) _freeCount = 1;
        }

        private static readonly MethodInfo ChargeBuiltMethod =
            typeof(Mapper).GetMethod(nameof(ChargeBuilt), BindingFlags.NonPublic | BindingFlags.Static)!;

        /// <summary>A construction that counts its object first.</summary>
        internal static Expression Charged(Expression construction) =>
            Expression.Block(construction.Type, Expression.Call(ChargeBuiltMethod), construction);

        /// <summary>Records the limit for this thread's call, then throws it.</summary>
        private static Exception Trip()
        {
            var hit = TooManyObjects(MaxObjectsPerCall, _preserving);
            _limitHit = hit;
            return hit;
        }

        internal static void DecrementDepth(object source, object scope, bool checksInstances)
        {
            if (!checksInstances)
            {
                DecrementDepth(source, scope);
                return;
            }

            // Entered without the set past the ceiling, so nothing to take out of it.
            LeaveLevel();

            var steps = _stepsOnPath;
            if (steps is null) return;

            // Left by an exception, a map of the core's: no copy made since it started stays
            // reachable, so a half-filled object is never handed out later in the call.
            var step = new PathStep(source, scope);
            if (_preserving && scope is Type && _copies is { Count: > 0 } && steps.TryGetValue(step, out var started) && started != Finished)
            {
                VoidSince(started);
            }

            if (_mappingDepth == 0) steps.Clear();
            else steps.Remove(step);
        }

        /// <summary>
        /// Every how many levels a limit exception on its way out is caught and thrown afresh.
        /// </summary>
        /// <remarks>
        /// On .NET 6 and 8 the time a throw takes grows with the square of the compiled maps it
        /// goes past. In one throw, a graph too deep for an 8 MB stack took 17 seconds to say so.
        /// A prime, because a shape can take two or three levels to get back to the same method,
        /// and every method on such a loop has to come by a level that ends a stretch.
        /// </remarks>
        internal const uint LevelsPerThrow = 251;

        /// <summary>Whether a limit exception is thrown afresh from the level this thread is on.</summary>
        internal static bool EndsStretch() => (uint)_mappingDepth % LevelsPerThrow == LevelsPerThrow - 1;

        /// <summary>
        /// Runs a map, and throws a limit exception that comes out of it afresh.
        /// </summary>
        /// <remarks>
        /// Thrown after the catch and not in it: there the stack below is given back, so a deep
        /// graph needs no more of it. Not through ExceptionDispatchInfo, which keeps the stack
        /// trace so far, and copying that is what takes the time. Any other exception goes past
        /// untouched, with its whole stack trace.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static TResult RunStretch<TSource, TResult>(Func<TSource, TResult> map, TSource source)
        {
            CallStoppedException stopped;
            try
            {
                return map(source);
            }
            catch (CallStoppedException hit)
            {
                stopped = hit;
            }

            throw stopped;
        }

        internal static bool HasStackHeadroom()
        {
#if NETSTANDARD2_0
            try
            {
                System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
                return true;
            }
            catch (InsufficientExecutionStackException)
            {
                return false;
            }
#else
            return System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack();
#endif
        }

        internal static void DecrementDepth(object source) => DecrementDepth(source, AnyScope);

        internal static void DecrementDepth(object source, object scope)
        {
            if (_mappingDepth > MaxDepth) _onPath?.Remove(new PathStep(source, scope));
            LeaveLevel();
        }

        private static void LeaveLevel()
        {
            if (_mappingDepth > 0) _mappingDepth--;

            // Back at the top, so nothing is on the path. Cleared rather than freed, because the next
            // deep map on this thread would otherwise allocate it again.
            if (_mappingDepth == 0)
            {
                _onPath?.Clear();
                if (!_callHeld)
                {
                    _objectsInCall = 0;
                    _limitHit = null;
                    if (_preserving) ForgetCopies();
                    _preserving = false;
                }
            }
        }

        #endregion

        #region Cache Helpers

        /// <summary>
        /// Reads the MapTo delegate cache, counting the hit or the miss when statistics are live.
        /// </summary>
        /// <remarks>
        /// The counters used to be written by a method nothing called. Both real read paths reached
        /// the caches inline, so <c>CacheInfo().Hits</c> and <c>Misses</c> reported zero under any
        /// load, and <c>HitRatio</c> divided zero by zero into a constant zero. A metric that always
        /// reads zero while looking live is worse than an absent one, because it invites someone to
        /// tune <c>MaxCacheSize</c> against it.
        ///
        /// Counting happens on the LRU path only, which is what the properties have always
        /// documented and is also the only path where the number means anything: the unbounded cache
        /// has no capacity to tune. Keeping the atomic off the default warm path matters, because an
        /// interlocked increment on one shared cache line, taken on every single map call, is a
        /// throughput regression on a path measured in tens of nanoseconds.
        /// </remarks>
        /// <summary>The delegate for this pair, rebuilding it only when nothing has claimed it.</summary>
        /// <remarks>
        /// A miss consults the registry before compiling anything. Under the bounded cache a
        /// registered pair could be evicted like any other entry, and the rebuild then compiled an
        /// expression tree and answered with it, so the untyped door returned the engine's result
        /// while the typed door still returned the registration: the two doors disagreed for the
        /// rest of the process. The typed cache pins registrations during its trim and the untyped
        /// one cannot, since eviction there is the whole point of the bound, so the fix belongs on
        /// the rebuild. Eviction now costs a re-resolve rather than a wrong answer.
        /// </remarks>
        private static Func<object, T> GetOrAddMapToDelegate<T>((Type, Type) key, Func<(Type, Type), Delegate> factory)
        {
            // The bounded cache fields are volatile and UseLruCache sets them to null. Checking the
            // field and then reading it again let a toggle land in between, and the second read
            // threw NullReferenceException from a map call. Every reader takes one local copy.
            var lru = _lruMapToCache;
            if (_useLruCache && lru != null)
            {
                if (lru.TryGetValue(key, out var cached))
                {
                    System.Threading.Interlocked.Increment(ref _cacheHits);
                    return (Func<object, T>)cached;
                }

                System.Threading.Interlocked.Increment(ref _cacheMisses);

                if (_generatedPairs.TryGetValue(key, out var reapply))
                {
                    reapply();

                    if (lru.TryGetValue(key, out var restored))
                    {
                        return (Func<object, T>)restored;
                    }
                }

                return (Func<object, T>)lru.GetOrAdd(key, factory);
            }

            return (Func<object, T>)_mapToCache.GetOrAdd(key, factory);
        }

        private static Action<object, object> GetOrAddMapDelegate((Type, Type) key, Func<(Type, Type), Action<object, object>> factory)
        {
            var lru = _lruMapCache;
            if (_useLruCache && lru != null)
            {
                if (lru.TryGetValue(key, out var cached))
                {
                    System.Threading.Interlocked.Increment(ref _cacheHits);
                    return cached;
                }

                System.Threading.Interlocked.Increment(ref _cacheMisses);
                return lru.GetOrAdd(key, factory);
            }

            return _mapCache.GetOrAdd(key, factory);
        }

        #endregion

        #region MapTo<T> - Single Object

        // Reset actions for the strongly-typed caches below, one per closed generic pair that has
        // been initialized. The cache itself stays a static field on TypedMapperCache<TSource,TDest>
        // because that is what makes the typed path fast: a static field read, no dictionary lookup
        // and no tuple key. But a per-closed-generic static is unreachable from ClearCache(), so
        // every typed mapper was invisible to CacheInfo(), survived ClearCache(), and was never
        // bounded by MaxCacheSize. In an application that closes generics over many type pairs that
        // is a permanent, unreportable retention of compiled delegates.
        //
        // Registering a reset action costs one dictionary insert per pair, once, at compile time.
        // The warm read path is untouched.
        private static readonly ConcurrentDictionary<(Type, Type), Action> _typedCacheResetters = new();
        private static readonly ConcurrentQueue<(Type, Type)> _typedCacheOrder = new();

        /// <summary>
        /// Number of compiled mappers held by the strongly-typed cache.
        /// </summary>
        internal static int TypedCacheCount => _typedCacheResetters.Count;

        private static void ResetTypedCaches()
        {
            foreach (var reset in _typedCacheResetters.Values)
            {
                reset();
            }
            _typedCacheResetters.Clear();
            while (_typedCacheOrder.TryDequeue(out _)) { }
        }

        /// <summary>
        /// Applies MaxCacheSize to the typed cache by evicting in registration order.
        /// </summary>
        /// <remarks>
        /// First-in rather than least-recently-used: a static field read leaves no access record to
        /// order by, and adding one would put a write on the path this cache exists to keep fast.
        /// The bound is what matters here; which entry goes is a secondary concern.
        /// </remarks>
        private static void TrimTypedCache()
        {
            // A generated registration is never evicted. The order is first in, and module
            // initializers run first, so registrations were always the oldest and went first: under
            // the bounded cache a declared pair degraded to the engine lane permanently once enough
            // other pairs had been mapped, because the rebuild path does not consult the registry.
            // The untyped cache already treats registrations this way, since Set never enqueues into
            // the access order. This makes the typed side agree.
            var scanned = 0;
            var capacity = _typedCacheOrder.Count;

            while (_typedCacheResetters.Count > _maxCacheSize
                   && scanned++ < capacity
                   && _typedCacheOrder.TryDequeue(out var oldest))
            {
                if (_generatedPairs.ContainsKey(oldest))
                {
                    _typedCacheOrder.Enqueue(oldest);
                    continue;
                }

                if (_typedCacheResetters.TryRemove(oldest, out var reset))
                {
                    reset();
                }
            }
        }

        // PERFORMANCE: Strongly-typed cache avoids boxing and enables faster lookups
        // Thread-safety: Single volatile write of an immutable entry object ensures atomicity
        private static class TypedMapperCache<TSource, TDest>
        {
            private static volatile TypedMapperCacheEntry<TSource, TDest>? _entry;

            public static TypedMapperCacheEntry<TSource, TDest>? Entry => _entry;

            /// <summary>Stores an entry, unconditionally. Only a registration may call this.</summary>
            public static void Initialize(Func<TSource, TDest> mapper, bool requiresDepthTracking) =>
                Store(new TypedMapperCacheEntry<TSource, TDest>(mapper, requiresDepthTracking));

            /// <summary>Stores an entry the engine compiled, and yields to anything already there.</summary>
            /// <remarks>
            /// An unconditional write here lost completed registrations. Thread A takes the cold
            /// path, spends a slow Expression.Compile, and writes; thread B calls RegisterGenerated
            /// and writes; A finishes last and its engine-built entry wins. Both calls returned
            /// successfully and the registration was gone for the rest of the process, because the
            /// cold path never runs again and nothing rechecks the registry. Measured at roughly two
            /// thirds of three thousand interleavings, and it left the typed and untyped doors
            /// answering differently for the same pair.
            ///
            /// A registration is a statement about the pair; an engine build is a cache fill. The
            /// cache fill is the one that gives way.
            /// </remarks>
            public static void InitializeFromEngine(Func<TSource, TDest> mapper, bool requiresDepthTracking)
            {
                var candidate = new TypedMapperCacheEntry<TSource, TDest>(mapper, requiresDepthTracking);
                if (System.Threading.Interlocked.CompareExchange(ref _entry, candidate, null) != null) return;

                Register();
            }

            private static void Store(TypedMapperCacheEntry<TSource, TDest> entry)
            {
                _entry = entry;
                Register();
            }

            private static void Register()
            {

                var key = (typeof(TSource), typeof(TDest));
                if (_typedCacheResetters.TryAdd(key, static () => _entry = null))
                {
                    _typedCacheOrder.Enqueue(key);
                    if (_useLruCache)
                    {
                        TrimTypedCache();
                    }
                }
            }
        }

        private sealed class TypedMapperCacheEntry<TSource, TDest>
        {
            public readonly Func<TSource, TDest> CompiledMapper;
            public readonly bool RequiresDepthTracking;
            public readonly bool ChecksInstances;
            public readonly bool ReusesCopies;
            public TypedMapperCacheEntry(Func<TSource, TDest> mapper, bool requiresDepthTracking)
            {
                CompiledMapper = mapper;
                RequiresDepthTracking = requiresDepthTracking;
                ChecksInstances = requiresDepthTracking && CanReachItself(typeof(TSource));
                ReusesCopies = ChecksInstances && Reuses(typeof(TSource), typeof(TDest));
            }
        }

        /// <summary>
        /// Registers a mapper built at compile time, so the engine invokes it instead of compiling one.
        /// </summary>
        /// <remarks>
        /// The seam the source generator writes through. The engine already separates how a mapper is
        /// made from how it is used: the first map of a pair builds a delegate, a cache holds it, and
        /// every later call just invokes it. So a generated mapper replaces the factory, not the
        /// engine, and everything the engine does around it is unchanged.
        ///
        /// It fills every cache the entry points read, which is three rather than one. Registering
        /// only the typed cache would have made a generated mapping apply to
        /// <c>MapTo&lt;TSource, TDest&gt;()</c> and not to <c>MapTo&lt;TDest&gt;(object)</c>, which
        /// is the call every example in the README uses, nor to nested members, nor to collections.
        /// The compiled list loop is dropped for the pair rather than filled, so the next collection
        /// map rebuilds a loop that calls the generated element mapper.
        ///
        /// Calling this for a pair that has already been mapped replaces what the engine compiled.
        /// That is deliberate: a module initializer runs before user code, but a library loaded later
        /// should still win for its own pairs rather than lose to whatever ran first.
        /// </remarks>
        /// <typeparam name="TSource">The source type.</typeparam>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="mapper">The compile-time mapper for this pair.</param>
        /// <param name="requiresDepthTracking">
        /// Whether the source type can form a cycle. Pass what <c>HasNestedComplexTypes</c> would
        /// answer for <typeparamref name="TSource"/>; the generator knows this statically.
        /// </param>
        public static void RegisterGenerated<TSource, TDest>(
            Func<TSource, TDest> mapper, bool requiresDepthTracking)
        {
            if (mapper is null) throw new ArgumentNullException(nameof(mapper));

            // Recorded as well as applied. A generated mapper is a registration, not something the
            // engine compiled, so clearing the caches must not lose it: the module initializer that
            // registered it has already run and will not run again, and the pair would quietly fall
            // back to the expression builder for the rest of the process.
            _generatedPairs[(typeof(TSource), typeof(TDest))] = () => ApplyGenerated(mapper, requiresDepthTracking);
            ApplyGenerated(mapper, requiresDepthTracking);

            // A loop compiled earlier inlined the expression tree for this pair. Dropping it makes
            // the next collection map rebuild against the generated mapper rather than keep using
            // the one this call just replaced.
            foreach (var entry in _listLoopCache)
            {
                if (entry.Key.Item2 == typeof(TDest)) _listLoopCache.TryRemove(entry.Key, out _);
            }

            // A nested-member holder caches what it resolved last time and keeps it while the source
            // type still matches and the generation still matches. Dropping the list loop alone left
            // those holders untouched, so a parent mapped before this call kept invoking the
            // delegate this call replaced: map a parent, register, map the parent again, and the
            // nested member still came back from the expression builder. Bumping the generation is
            // what makes them re-resolve.
            System.Threading.Interlocked.Increment(ref _cacheGeneration);
        }

        private static void ApplyGenerated<TSource, TDest>(Func<TSource, TDest> generated, bool requiresDepthTracking)
        {
            // A generated mapper builds in code this library never compiled, so its object is
            // counted here, for the typed cache, the untyped one and every list loop reading them.
            Func<TSource, TDest> mapper = source =>
            {
                ChargeBuilt();
                return generated(source);
            };
            TypedMapperCache<TSource, TDest>.Initialize(mapper, requiresDepthTracking);

            // The untyped door keys on the runtime type of the source, so a generated mapper for
            // TSource answers for an instance of exactly TSource. A derived instance still resolves
            // its own pair, generated or compiled.
            var key = (typeof(TSource), typeof(TDest));
            Func<object, TDest> untyped = source => mapper((TSource)source);

            var lru = _lruMapToCache;
            if (_useLruCache && lru != null)
            {
                // A replacing write, not GetOrAdd. Under the bounded cache a pair mapped before this
                // registration already had a compiled delegate stored, and GetOrAdd keeps whichever
                // arrived first, so the generated mapper never applied for the rest of the process.
                lru.Set(key, untyped);
            }
            else
            {
                _mapToCache[key] = untyped;
            }
        }

        /// <summary>
        /// Forgets every generated registration, so a clear no longer puts them back.
        /// </summary>
        /// <remarks>
        /// Internal because nothing in a running application should want it. A generator registers
        /// from a module initializer and the registration is meant to last the process. Tests are
        /// the exception: registrations outlive <c>ClearCache</c> by design now, so without this a
        /// pair registered by one test would answer for the next one.
        /// </remarks>
        internal static void ResetGeneratedRegistrations()
        {
            _generatedPairs.Clear();
            ClearCache();
        }

        /// <summary>
        /// Re-applies every generated registration after the caches have been emptied.
        /// </summary>
        private static void ReapplyGenerated()
        {
            foreach (var apply in _generatedPairs.Values)
            {
                apply();
            }
        }

        /// <summary>
        /// The generated element mapper for a pair, or null when the pair was not generated.
        /// </summary>
        private static Func<object, TDest>? GeneratedElementMapper<TDest>(Type elementType)
        {
            if (!_generatedPairs.ContainsKey((elementType, typeof(TDest)))) return null;
            return _mapToCache.TryGetValue((elementType, typeof(TDest)), out var cached)
                ? (Func<object, TDest>)cached
                : null;
        }

        /// <summary>
        /// Pairs whose mapper came from a generator rather than from the expression builder.
        /// </summary>
        /// <remarks>
        /// Both kinds live in the same delegate cache, because every entry point should invoke them
        /// the same way. The one place the difference matters is the compiled list loop, which earns
        /// its speed by inlining the expression tree for the element type. There is no expression to
        /// inline for a generated pair, and inlining what the builder would have produced would
        /// quietly ignore the generated mapper, so the loop stands aside and the element delegate is
        /// invoked per item instead. That is the slower loop and the faster mapper.
        /// </remarks>
        private static readonly ConcurrentDictionary<(Type, Type), Action> _generatedPairs = new();

        /// <summary>
        /// High-performance strongly-typed mapping. Use this when source type is known at compile time.
        /// </summary>
        public static TDest? MapTo<TSource, TDest>(this TSource? source)
        {
            if (source is null) return default;
            if (!_callHeld)
            {
                if (ScalarsOnly<TDest>.Is && _mappingDepth == 0 && !_preserveReferences
                    && TypedMapperCache<TSource, TDest>.Entry is { } scalars)
                {
                    return MapIntoScalars(source!, scalars.CompiledMapper);
                }

                return MapToHeld<TSource, TDest>(source);
            }

            // FAST PATH: Read entry once into local for thread-safe access
            var entry = TypedMapperCache<TSource, TDest>.Entry;
            if (entry != null)
            {
                if (entry.RequiresDepthTracking)
                {
                    if (_preserving) return MapTypedPreserving(source, entry);
                    if (!IncrementDepth(source, typeof(TDest), entry.ChecksInstances)) return default;
                    try
                    {
                        if (EndsStretch()) return RunStretch(entry.CompiledMapper, source);
                        return entry.CompiledMapper(source);
                    }
                    finally
                    {
                        DecrementDepth(source, typeof(TDest), entry.ChecksInstances);
                    }
                }
                return entry.CompiledMapper(source);
            }

            // Cold path: Build and cache the typed mapper
            return BuildAndCacheTypedMapper<TSource, TDest>(source);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static TDest? MapTypedPreserving<TSource, TDest>(TSource source, TypedMapperCacheEntry<TSource, TDest> entry)
        {
            // Reused only for an instance of exactly the declared type, whose copy is the one the
            // object door would make. A derived instance maps as it did.
            if (entry.ReusesCopies && Reused(source!, typeof(TDest)) is { } copy) return (TDest)copy;
            if (!IncrementDepth(source!, typeof(TDest), entry.ChecksInstances)) return default;
            try
            {
                return Kept(source!, typeof(TDest), EndsStretch() ? RunStretch(entry.CompiledMapper, source) : entry.CompiledMapper(source), typeof(TSource));
            }
            finally
            {
                DecrementDepth(source!, typeof(TDest), entry.ChecksInstances);
            }
        }

        private static TDest? BuildAndCacheTypedMapper<TSource, TDest>(TSource source)
        {
            var sourceType = typeof(TSource);
            DynamicCodeGuard.EnsureSupported(sourceType, typeof(TDest));

            // Build the strongly-typed mapper and determine depth tracking
            // A collection pair is handed to the untyped door, which tracks the instance itself.
            // Tracking it here as well entered the same (source, destination) step twice, and the
            // inner entry was refused as a cycle, so an array or dictionary pair came back null.
            bool requiresDepthTracking = !IsCollectionPair(sourceType, typeof(TDest))
                && HasNestedComplexTypes(sourceType);
            var mapper = BuildTypedMapper<TSource, TDest>();

            // The yielding write, because a registration may have landed while this was compiling.
            TypedMapperCache<TSource, TDest>.InitializeFromEngine(mapper, requiresDepthTracking);

            // Execute with depth tracking if needed
            if (requiresDepthTracking)
            {
                bool checksInstances = CanReachItself(sourceType);
                if (_preserving && Reuses(sourceType, typeof(TDest)) && Reused(source!, typeof(TDest)) is { } copy) return (TDest)copy;

                // The public entry point returned for a null source before getting here.
                if (!IncrementDepth(source!, typeof(TDest), checksInstances)) return default;
                try
                {
                    return _preserving ? Kept(source!, typeof(TDest), mapper(source), sourceType) : mapper(source);
                }
                finally
                {
                    DecrementDepth(source!, typeof(TDest), checksInstances);
                }
            }
            return mapper(source);
        }

        internal static bool NeedsDepthTracking(Type type) => DepthTracking(type) != NoDepth;

        /// <summary>Whether a type needs its level counted, and whether its instances are checked.</summary>
        internal static bool TracksDepth(Type type, out bool checksInstances)
        {
            var tracking = DepthTracking(type);
            checksInstances = tracking == ChecksInstances;
            return tracking != NoDepth;
        }

        private static int DepthTracking(Type type)
        {
            return _needsDepthTrackingCache.GetOrAdd(type, ComputeDepthTracking);
        }

        private static int ComputeDepthTracking(Type type)
        {
            if (!HasNestedComplexTypes(type)) return NoDepth;
            return ReachesItself(type) ? ChecksInstances : CountsDepth;
        }

        /// <summary>
        /// Whether an instance of this type can hold, some members down, an instance of its own type.
        /// </summary>
        internal static bool CanReachItself(Type type) => DepthTracking(type) == ChecksInstances;

        /// <summary>
        /// Walks the declared member types from <paramref name="type"/> looking for a way back to it.
        /// </summary>
        /// <remarks>
        /// A customer holding orders that each hold a customer is the shape this is for. Below
        /// <see cref="MaxDepth"/> nothing was checked, so every order expanded the whole customer
        /// again: two orders built 131,071 customers and three did not return. The number of orders
        /// is data, so the cost has to be decided by the graph and not by a power of it.
        ///
        /// The walk reads declared types, so it answers yes for a member declared as object, an
        /// interface or an abstract class, which can hold anything. A member declared as a class
        /// can also hold a class derived from it, with members of its own: an owner whose pet,
        /// declared Pet, is a Dog that points back at the owner. Missing that let the owner repeat
        /// once before the dog did, and an owner with n such pets built about n factorial owners
        /// (eight pets, 109,601). So the classes derived from a member's type in that type's own
        /// assembly are walked too. One declared in another assembly is not seen, and that cycle
        /// stops one turn later, at the derived instance.
        /// </remarks>
        private static bool ReachesItself(Type type)
        {
            var seen = new HashSet<Type> { type };
            var pending = new Stack<Type>();
            pending.Push(type);

            bool Visit(Type held)
            {
                if (held.IsAssignableFrom(type) || held.IsInterface || held.IsAbstract) return true;

                // Nothing in the core library holds a caller's type except through a type argument.
                if (!held.IsGenericType && held.Assembly == typeof(object).Assembly) return false;

                // A generic type holding a larger instance of itself, G<T> with a G<List<T>>
                // member, never runs out of new types to visit, and the walk did not return.
                // Past a nesting no real graph has, the answer is yes, which only costs the
                // instance check.
                if (GenericNesting(held) > MaxGenericNesting) return true;

                if (!seen.Add(held)) return false;
                pending.Push(held);

                var derivedClasses = DerivedClassesOf(held);
                if (derivedClasses is null) return true;

                foreach (var derived in derivedClasses)
                {
                    if (derived.IsAssignableFrom(type)) return true;
                    if (seen.Add(derived)) pending.Push(derived);
                }

                return false;
            }

            while (pending.Count > 0)
            {
                var current = pending.Pop();
                var ownCollection = IsOwnCollection(current);
                var props = current.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].GetIndexParameters().Length != 0 || props[i].GetGetMethod() is null) continue;

                    // What the framework gives a collection, Count or Comparer, holds nothing of the caller's.
                    if (ownCollection && IsFrameworkAssembly(props[i].DeclaringType!.Assembly)) continue;

                    var memberType = props[i].PropertyType;
                    var held = HeldType(memberType);
                    if (held is not null && Visit(held)) return true;

                    // A collection class of the caller's own is mapped as an object when the
                    // destination member is not a collection, and then its own members are read.
                    // Judged only by its elements, Pet : IEnumerable<int> holding an Owner was
                    // passed over and the owner repeated down to MaxDepth.
                    if (held != memberType && IsOwnCollection(memberType) && Visit(memberType)) return true;
                }
            }

            return false;
        }

        private static bool IsOwnCollection(Type type) =>
            type != typeof(string) && !type.IsArray && !type.IsInterface
            && typeof(System.Collections.IEnumerable).IsAssignableFrom(type)
            && !IsFrameworkAssembly(type.Assembly);

        private static bool HasOwnReadableMember(Type type)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length == 0 && property.GetGetMethod() != null
                    && !IsFrameworkAssembly(property.DeclaringType!.Assembly))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Whether an assembly is the core library or signed with one of the framework's keys.
        /// </summary>
        /// <remarks>
        /// Not by name: any assembly can be called System or Microsoft.Contoso.Models, and a
        /// collection class in one was judged by its elements alone, so a member that pointed back
        /// went unread. An assembly this does not know is walked as the caller's own, which checks
        /// more, not less.
        /// </remarks>
        internal static bool IsFrameworkAssembly(Assembly assembly)
        {
            if (assembly == typeof(object).Assembly) return true;
            if (assembly.IsDynamic) return false;

            var token = assembly.GetName().GetPublicKeyToken();
            if (token is null || token.Length != 8) return false;

            var key = 0UL;
            for (var i = 0; i < 8; i++) key = (key << 8) | token[i];
            return Array.IndexOf(FrameworkKeyTokens, key) >= 0;
        }

        // The public key tokens of the .NET runtime, the BCL packages, netstandard and
        // Microsoft.Extensions / ASP.NET Core.
        private static readonly ulong[] FrameworkKeyTokens =
        {
            0xb77a5c561934e089, // ECMA: mscorlib, System, System.Core
            0xb03f5f7f11d50a3a, // Microsoft: most System.* assemblies
            0x7cec85d7bea7798e, // System.Private.CoreLib and its siblings
            0xcc7b13ffcd2ddd51, // netstandard and the .NET Foundation packages
            0xadb9793829ddae60, // Microsoft.Extensions.*, Microsoft.AspNetCore.*
            0x31bf3856ad364e35, // Microsoft shared assemblies
        };

        // Weak on the assembly, so a collectible one that is unloaded is not kept alive by this.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<System.Reflection.Assembly, Dictionary<Type, List<Type>>> _derivedByAssembly = new();

        private const int MaxGenericNesting = 8;

        /// <summary>How many generic arguments or array elements deep a type is built.</summary>
        private static int GenericNesting(Type type)
        {
            if (type.IsArray) return 1 + GenericNesting(type.GetElementType()!);
            if (!type.IsGenericType) return 0;

            var deepest = 0;
            foreach (var argument in type.GetGenericArguments())
            {
                deepest = Math.Max(deepest, GenericNesting(argument));
            }

            return 1 + deepest;
        }

        /// <summary>The classes in <paramref name="type"/>'s own assembly that derive from it, at any depth.</summary>
        /// <remarks>Read once per assembly, when a pair is first planned.</remarks>
        /// <returns>Null when a generic one cannot be closed over the arguments of <paramref name="type"/>.</returns>
        private static IReadOnlyList<Type>? DerivedClassesOf(Type type)
        {
            if (type.IsSealed || type.IsValueType || type.IsInterface) return Array.Empty<Type>();

            var byBase = _derivedByAssembly.GetValue(type.Assembly, static assembly =>
            {
                Type?[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types;
                }

                var found = new Dictionary<Type, List<Type>>();
                foreach (var candidate in types)
                {
                    if (candidate is null || !candidate.IsClass) continue;

                    for (var at = candidate.BaseType; at != null && at.Assembly == assembly; at = at.BaseType)
                    {
                        var key = BaseKey(at);
                        if (!found.TryGetValue(key, out var list)) found[key] = list = new List<Type>();
                        list.Add(candidate);
                    }
                }

                return found;
            });

            if (!byBase.TryGetValue(BaseKey(type), out var candidates)) return Array.Empty<Type>();
            if (!type.IsGenericType && !candidates.Exists(c => c.ContainsGenericParameters)) return candidates;

            // Keyed by the generic definition, so Dog<T> : Pet<T> is found for Pet<int>. It is
            // closed over the member's own arguments; one whose arguments cannot be read off its
            // base could close over anything, and the caller then assumes the cycle.
            var derived = new List<Type>();
            foreach (var candidate in candidates)
            {
                var closed = candidate;
                if (candidate.ContainsGenericParameters && !TryClose(candidate, type, out closed)) return null;
                if (closed != null && closed != type && type.IsAssignableFrom(closed)) derived.Add(closed);
            }

            return derived;
        }

        private static Type BaseKey(Type type) =>
            type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;

        /// <summary>
        /// Closes an open derived class over the arguments of <paramref name="baseType"/>, or
        /// leaves <paramref name="closed"/> null when it cannot derive from it.
        /// </summary>
        /// <returns>False when an argument of the derived class is not fixed by its base.</returns>
        private static bool TryClose(Type candidate, Type baseType, out Type? closed)
        {
            closed = null;

            var at = candidate.BaseType;
            while (at != null && BaseKey(at) != BaseKey(baseType)) at = at.BaseType;
            if (at is null) return true;

            var parameters = candidate.GetGenericArguments();
            var bound = new Type?[parameters.Length];
            if (at.IsGenericType)
            {
                var declared = at.GetGenericArguments();
                var actual = baseType.GetGenericArguments();
                for (var i = 0; i < declared.Length; i++)
                {
                    if (declared[i].IsGenericParameter && declared[i].DeclaringType == candidate)
                    {
                        var position = declared[i].GenericParameterPosition;
                        if (bound[position] != null && bound[position] != actual[i]) return true;
                        bound[position] = actual[i];
                    }
                    else if (declared[i].ContainsGenericParameters)
                    {
                        return false;
                    }
                    else if (declared[i] != actual[i])
                    {
                        return true;
                    }
                }
            }

            for (var i = 0; i < bound.Length; i++)
            {
                if (bound[i] is null) return false;
            }

            try
            {
                closed = candidate.MakeGenericType(bound!);
            }
            catch (ArgumentException)
            {
                // A constraint the arguments do not meet, so no such class can be held.
            }

            return true;
        }

        /// <summary>The type a member can hold an instance of, or null when it holds no reference.</summary>
        private static Type? HeldType(Type memberType)
        {
            HashSet<Type>? seen = null;
            while (true)
            {
                if (memberType == typeof(string) || memberType.IsPrimitive || memberType.IsEnum) return null;
                if (!typeof(System.Collections.IEnumerable).IsAssignableFrom(memberType)) return memberType;

                // A collection is judged by what it holds, and one that does not say holds anything.
                var element = GetEnumerableElementType(memberType);
                if (element is null) return typeof(object);
                if (element == memberType) return memberType;

                // A of B where B is a collection of A never gets past collections, and the walk
                // did not return. Such a member can hold whatever either can, so it holds anything.
                if (!(seen ??= new HashSet<Type> { memberType }).Add(element)) return typeof(object);
                memberType = element;
            }
        }

        /// <summary>
        /// Whether a type can take part in a reference cycle, and so needs depth tracking.
        /// </summary>
        /// <remarks>
        /// This used to treat any <c>IEnumerable</c> property as harmless, so a type whose only
        /// recursion ran through a collection of itself was judged acyclic. Depth tracking was then
        /// skipped and the collection path recursed with no ceiling: a tree node holding a
        /// <c>List</c> of its own type with a back edge overflowed the stack and took the process
        /// down with an uncatchable <c>StackOverflowException</c>. The ASP.NET Core helpers map on
        /// this path, so a self-referential request body was a remote crash.
        ///
        /// A collection is now judged by what it holds, not by being a collection.
        /// </remarks>
        private static bool HasNestedComplexTypes(Type type)
        {
            var props = GetCachedReadableProperties(type);
            for (int i = 0; i < props.Length; i++)
            {
                if (CanHoldMappableReference(props[i].PropertyType))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool CanHoldMappableReference(Type propType) =>
            CanHoldMappableReference(propType, null);

        /// <summary>
        /// Whether a member of this type could hold a reference worth following, and therefore
        /// could take part in a cycle.
        /// </summary>
        /// <param name="propType">The declared member type.</param>
        /// <param name="seen">
        /// Element types already being examined on this walk. Null until the walk descends, so the
        /// common case of a member that is not a collection allocates nothing.
        /// </param>
        /// <remarks>
        /// The walk has to be cycle-aware itself. A type declared as <c>IEnumerable&lt;Self&gt;</c>
        /// has itself as its own element type, so asking the element the same question recurses
        /// forever and overflows the stack, which is the exact failure this predicate exists to
        /// prevent. Revisiting a type means it can reach itself, so the answer is yes and the walk
        /// stops there.
        ///
        /// Value types are examined rather than dismissed. A struct is not a reference, but a
        /// generic one can hold references in its arguments, and a
        /// <c>Dictionary&lt;string, Node&gt;</c> enumerates as
        /// <c>KeyValuePair&lt;string, Node&gt;</c>. Treating that struct as inert would judge a
        /// dictionary of nodes acyclic and put the crash back.
        /// </remarks>
        private static bool CanHoldMappableReference(Type propType, HashSet<Type>? seen)
        {
            if (propType == typeof(string) || propType.IsPrimitive || propType.IsEnum)
            {
                return false;
            }

            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(propType))
            {
                // A collection class of the caller's own with members of its own can be mapped as
                // an object, and a class derived from it can hold anything. See ReachesItself.
                if (IsOwnCollection(propType) && HasOwnReadableMember(propType)) return true;

                var element = GetEnumerableElementType(propType);

                // A non-generic IEnumerable advertises nothing about what it holds, so it has to be
                // assumed capable of holding a cycle. Guessing the other way is how this crashed.
                if (element is null)
                {
                    return true;
                }

                seen ??= new HashSet<Type>();
                if (!seen.Add(propType))
                {
                    return true;
                }

                return CanHoldMappableReference(element, seen);
            }

            if (propType.IsValueType)
            {
                if (!propType.IsGenericType)
                {
                    return false;
                }

                var arguments = propType.GetGenericArguments();
                for (int i = 0; i < arguments.Length; i++)
                {
                    seen ??= new HashSet<Type>();
                    if (!seen.Add(propType))
                    {
                        return true;
                    }

                    if (CanHoldMappableReference(arguments[i], seen))
                    {
                        return true;
                    }
                }

                return false;
            }

            return propType.IsClass || propType.IsInterface;
        }

        private static Type? GetEnumerableElementType(Type type)
        {
            if (type.IsArray)
            {
                return type.GetElementType();
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                return type.GetGenericArguments()[0];
            }

            var interfaces = type.GetInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                if (interfaces[i].IsGenericType && interfaces[i].GetGenericTypeDefinition() == typeof(IEnumerable<>))
                {
                    return interfaces[i].GetGenericArguments()[0];
                }
            }

            return null;
        }

        private static Func<TSource, TDest> BuildTypedMapper<TSource, TDest>()
        {
            var sourceType = typeof(TSource);
            var destType = typeof(TDest);
            var sourceParam = Expression.Parameter(sourceType, "source");

            // A value mapped on its own goes through the shared cascade, as the untyped path does.
            // Without this, 5.MapTo<int, long>() fell through to member mapping and returned 0.
            if ((sourceType.IsValueType || sourceType == typeof(string))
                && !PropertyConversion.IsNestedPair(sourceType, destType))
            {
                var direct = PropertyConversion.TryBuild(sourceParam, sourceType, destType, BuildNestedMapCall);
                if (direct is not null)
                {
                    return Expression.Lambda<Func<TSource, TDest>>(direct, sourceParam).Compile();
                }
            }

            // A collection pair has no members to bind, its items are the content. This door had
            // no branch for one, so List<Order> into List<OrderDto> went to the member path and
            // came back empty, and an array pair came back with length zero, with nothing thrown.
            // The untyped door maps the items, so the pair is handed to it.
            if (IsCollectionPair(sourceType, destType))
            {
                return static source => ((object)source!).MapTo<TDest>()!;
            }

            var sourceProps = GetCachedReadableProperties(sourceType);
            var destProps = GetCachedWritableProperties(destType);

            // For simple object-to-object mapping, build optimal expression
            if (destType.GetConstructor(Type.EmptyTypes) != null || destType.IsValueType)
            {
                var bindings = new List<MemberBinding>(destProps.Length);

                for (int i = 0; i < destProps.Length; i++)
                {
                    var destProp = destProps[i];
                    if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)) continue;

                    if (sourceProp != null)
                    {
                        var binding = CreateTypedPropertyBinding<TSource>(destProp, sourceProp, sourceParam);
                        if (binding != null) bindings.Add(binding);
                    }
                    else
                    {
                        // Try flattening
                        var flattenedBinding = TryBindFlattenedPath(destProp, sourceProps, sourceParam);
                        if (flattenedBinding != null) bindings.Add(flattenedBinding);
                    }
                }

                var init = Expression.MemberInit(Expression.New(destType), bindings);
                var body = Charged(WithFilledCollections(
                    WithCopyRegistered(init, sourceParam, sourceType, destType), sourceType, destType, sourceParam, ElementFill.Static));
                return Expression.Lambda<Func<TSource, TDest>>(body, sourceParam).Compile();
            }

            // Fallback to constructor-based mapping
            return BuildConstructorBasedMapper<TSource, TDest>(sourceParam, sourceProps);
        }

        /// <summary>Whether both sides are sequences, which the untyped door maps item by item.</summary>
        private static bool IsCollectionPair(Type sourceType, Type destType) =>
            typeof(System.Collections.IEnumerable).IsAssignableFrom(sourceType)
            && typeof(System.Collections.IEnumerable).IsAssignableFrom(destType)
            && sourceType != typeof(string) && destType != typeof(string);

        /// <summary>The constructor that builds a collection destination from the mapped items.</summary>
        /// <remarks>
        /// Most collections take <c>IEnumerable&lt;T&gt;</c>: HashSet, SortedSet, Queue, Stack and
        /// ObservableCollection. <c>Collection&lt;T&gt;</c> and <c>ReadOnlyCollection&lt;T&gt;</c>
        /// take <c>IList&lt;T&gt;</c> and nothing else. Looking for the first shape alone sent a
        /// <c>Collection&lt;T&gt;</c> to the member path, which built it and added nothing, and a
        /// <c>ReadOnlyCollection&lt;T&gt;</c> to the constructor path, which passed null for the
        /// parameter named list and threw ArgumentNullException out of the compiled delegate. The
        /// items arrive as a <c>List&lt;T&gt;</c>, which is both.
        /// </remarks>
        internal static ConstructorInfo? FindCollectionConstructor(Type destType, Type itemType) =>
            destType.GetConstructor(new[] { typeof(IEnumerable<>).MakeGenericType(itemType) })
            ?? destType.GetConstructor(new[] { typeof(IList<>).MakeGenericType(itemType) });

        private static MemberBinding? CreateTypedPropertyBinding<TSource>(PropertyInfo destProp, PropertyInfo sourceProp, ParameterExpression sourceParam)
        {
            var propExp = Expression.Property(sourceParam, sourceProp);

            var value = PropertyConversion.TryBuild(
                propExp, sourceProp.PropertyType, destProp.PropertyType, BuildNestedMapCall);

            return value is null ? null : Expression.Bind(destProp, value);
        }

        private static MemberBinding? TryCreateTypedFlattenedBinding<TSource>(PropertyInfo destProp, PropertyInfo[] sourceProps, ParameterExpression sourceParam)
        {
            for (int i = 0; i < sourceProps.Length; i++)
            {
                var sourceProp = sourceProps[i];
                var nestedProps = GetCachedReadableProperties(sourceProp.PropertyType);

                if (PropertyConversion.TryFindFlattenedSource(destProp, sourceProp, nestedProps, out var nestedProp)
                    && nestedProp != null)
                {
                    var parentAccess = Expression.Property(sourceParam, sourceProp);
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

        /// <summary>
        /// Completes a constructor-built destination by mapping the members the constructor did not.
        /// </summary>
        /// <remarks>
        /// The constructor parameters were matched and filled and the mapping stopped there, so a
        /// destination with a parameterized constructor came back with every other writable member
        /// still at its initialiser and nothing raised. That is the shape of most immutable DTOs
        /// and every positional record.
        ///
        /// A member whose name matches a constructor parameter is left alone: it already carries
        /// the value the constructor was given, and re-binding it would either duplicate that work
        /// or, for a get-only property, fail to build at all.
        /// </remarks>
        internal static Expression CompleteConstructedDestination(
            ConstructorInfo ctor,
            NewExpression newExp,
            PropertyInfo[] destProps,
            Expression typedSource,
            PropertyInfo[] sourceProps,
            Func<Expression, Type, Expression> nestedMapCall,
            ConstructedMember? memberRule = null)
        {
            var fromConstructor = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var parameter in ctor.GetParameters())
            {
                if (parameter.Name != null) fromConstructor.Add(parameter.Name);
            }

            List<MemberBinding>? bindings = null;

            for (int i = 0; i < destProps.Length; i++)
            {
                var destProp = destProps[i];
                if (!destProp.CanWrite) continue;
                if (fromConstructor.Contains(destProp.Name)) continue;
                if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)) continue;
                if (sourceProp is null) continue;

                var sourceValue = Expression.Property(typedSource, sourceProp);
                var value = PropertyConversion.TryBuild(
                    sourceValue,
                    sourceProp.PropertyType,
                    destProp.PropertyType,
                    nestedMapCall);

                if (value != null)
                {
                    if (memberRule != null) value = memberRule(destProp.Name, typedSource, sourceValue, value, out _);
                    (bindings ??= new List<MemberBinding>()).Add(Expression.Bind(destProp, value));
                }
            }

            return bindings is null ? newExp : Expression.MemberInit(newExp, bindings);
        }

        private static Func<TSource, TDest> BuildConstructorBasedMapper<TSource, TDest>(ParameterExpression sourceParam, PropertyInfo[] sourceProps)
        {
            var destType = typeof(TDest);
            var ctors = destType.GetConstructors();
            ConstructorInfo? ctor = null;
            int maxParams = -1;
            for (int i = 0; i < ctors.Length; i++)
            {
                var paramCount = ctors[i].GetParameters().Length;
                if (paramCount > maxParams)
                {
                    maxParams = paramCount;
                    ctor = ctors[i];
                }
            }

            if (ctor != null)
            {
                var ctorParams = ctor.GetParameters();
                var rules = MemberResolution.ResolveConstructor(ctor);
                var args = new List<Expression>(ctorParams.Length);
                for (int paramIdx = 0; paramIdx < ctorParams.Length; paramIdx++)
                {
                    var param = ctorParams[paramIdx];
                    if (rules[paramIdx].Ignored)
                    {
                        args.Add(MemberResolution.OmittedArgument(param, rules[paramIdx]));
                        continue;
                    }

                    var sourceProp = MemberResolution.FindSourceProperty(
                        sourceProps, rules[paramIdx].SourceName, param.Name ?? string.Empty);

                    if (sourceProp != null)
                    {
                        var propExp = Expression.Property(sourceParam, sourceProp);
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
                var body = CompleteConstructedDestination(
                    ctor, newExp, GetCachedWritableProperties(destType), sourceParam, sourceProps, BuildNestedMapCall);
                body = Charged(WithCopyRegistered(body, sourceParam, typeof(TSource), destType));
                return Expression.Lambda<Func<TSource, TDest>>(body, sourceParam).Compile();
            }

            return _ => default!;
        }

        /// <summary>
        /// Maps the source object to a new instance of the destination type T.
        /// </summary>
        /// <typeparam name="T">The target type.</typeparam>
        /// <param name="source">The source object.</param>
        /// <returns>A new instance of T mapped from source, or default(T) if source is null or already being mapped further up.</returns>
        /// <exception cref="InvalidOperationException">
        /// The graph is too deep for what is left of the thread's stack, or the call reached
        /// <see cref="MaxObjectsPerCall"/>. Nothing is returned rather than part of the graph.
        /// </exception>
        /// <remarks>
        /// Supports type coercion, nested objects, collections, and flattening.
        /// A reference back to an instance still being mapped returns default.
        /// </remarks>
        public static T? MapTo<T>(this object? source)
        {
            if (source is null) return default;
            if (!_callHeld)
            {
                if (ScalarsOnly<T>.Is && _mappingDepth == 0 && !_preserveReferences && !_useLruCache
                    && _mapToCache.TryGetValue((source.GetType(), typeof(T)), out var scalars))
                {
                    return MapIntoScalars(source, (Func<object, T>)scalars);
                }

                return MapToHeld<T>(source);
            }

            if (_preserving) return MapToPreserving<T>(source);

            var sourceType = source.GetType();
            var destType = typeof(T);
            var key = (sourceType, destType);

            // OPTIMIZATION: Fast path - inline cache check without method call
            if (!_useLruCache && _mapToCache.TryGetValue(key, out var cached))
            {
                // Depth tracking can only be skipped for types that cannot form cycles.
                // Skipping based on _mappingDepth == 0 would also disable tracking in recursive
                // calls (they see depth 0 too), turning circular graphs into stack overflows.
                var tracking = DepthTracking(sourceType);
                if (tracking == NoDepth)
                {
                    return ((Func<object, T>)cached)(source);
                }
                if (EndsStretch()) return MapToStretch<T>(source);
                if (!IncrementDepth(source, destType, tracking == ChecksInstances)) return default;
                try
                {
                    return ((Func<object, T>)cached)(source);
                }
                finally
                {
                    DecrementDepth(source, destType, tracking == ChecksInstances);
                }
            }

            return MapToNested<T>(source);
        }

        /// <summary>One level that throws a limit afresh. See <see cref="RunStretch"/>.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static T? MapToStretch<T>(object source)
        {
            CallStoppedException stopped;
            try
            {
                return MapToNested<T>(source);
            }
            catch (CallStoppedException hit)
            {
                stopped = hit;
            }

            throw stopped;
        }

        /// <summary>
        /// Maps an item of a list or a dictionary. Past the first levels it skips the door, whose frame is large
        /// until the runtime has optimized it.
        /// </summary>
        private static T? MapToHere<T>(object item) =>
            _mappingDepth >= _levelsWithoutStackCheck && _callHeld ? MapToNested<T>(item) : item.MapTo<T>();

        [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
        private static T? MapToNested<T>(object source)
        {
            if (_preserving) return MapToPreserving<T>(source);

            var sourceType = source.GetType();
            var destType = typeof(T);
            var key = (sourceType, destType);

            var depthTracking = DepthTracking(sourceType);
            bool checksInstances = depthTracking == ChecksInstances;
            if (!IncrementDepth(source, destType, checksInstances, depthTracking != NoDepth))
            {
                return default;
            }

            try
            {
                // Build the delegate
                var mapFunction = GetOrAddMapToDelegate<T>(key, CompileMapTo<T>);

                if (EndsStretch()) return RunStretch(mapFunction, source);
                return mapFunction(source);
            }
            finally
            {
                DecrementDepth(source, destType, checksInstances);
            }
        }

        /// <summary>Compiles the map of a pair for the untyped door.</summary>
        private static Delegate CompileMapTo<T>((Type, Type) k)
        {
            var sourceType = k.Item1;
            var destType = k.Item2;
            DynamicCodeGuard.EnsureSupported(sourceType, destType);
            var sourceParam = Expression.Parameter(typeof(object), "source");
            bool isSourceVisible = sourceType.IsVisible;
            var typedSource = Expression.Convert(sourceParam, sourceType);

            // --- 0. Direct Primitive/Value Mapping ---
            // Asks the shared cascade rather than deciding here. This block used to carry its
            // own reduced copy covering assignable types, ToString and the nullable underlying
            // type, and nothing else, so a value mapped on its own rather than as a property
            // silently lost every conversion the cascade performs: (object)42 into a long came
            // back as 0, and so did an enum into an int. It is the same defect as in-place Map,
            // one level up, and it also reached anything mapping dictionary values.
            if ((sourceType.IsValueType || sourceType == typeof(string))
                && !PropertyConversion.IsNestedPair(sourceType, destType))
            {
                var direct = PropertyConversion.TryBuild(typedSource, sourceType, destType, BuildNestedMapCall);
                if (direct is not null)
                {
                    return Expression.Lambda<Func<object, T>>(direct, sourceParam).Compile();
                }
            }

            // --- 0.5 Collection Mapping Support ---
            if (typeof(System.Collections.IEnumerable).IsAssignableFrom(sourceType) &&
                typeof(System.Collections.IEnumerable).IsAssignableFrom(destType) &&
                sourceType != typeof(string) && destType != typeof(string))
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

                var collectionMapMethod = typeof(Mapper).GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .First(m => m.Name == "MapTo" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(System.Collections.IEnumerable))
                    .MakeGenericMethod(targetItemType);

                var call = Expression.Call(collectionMapMethod, Expression.Convert(sourceParam, typeof(System.Collections.IEnumerable)));

                // Handle array destination
                if (destType.IsArray)
                {
                    var toArrayMethod = typeof(Enumerable).GetMethod("ToArray")!.MakeGenericMethod(targetItemType);
                    var toArrayCall = Expression.Call(toArrayMethod, call);
                    return Expression.Lambda<Func<object, T>>(Expression.Convert(toArrayCall, destType), sourceParam).Compile();
                }

                if (destType.IsAssignableFrom(collectionMapMethod.ReturnType))
                {
                    return Expression.Lambda<Func<object, T>>(Expression.Convert(call, destType), sourceParam).Compile();
                }

                // A dictionary destination is built by mapping keys and values separately. It
                // enumerates as KeyValuePair<K, V>, a struct with read-only properties, so
                // mapping the pair as an object yields a default pair with a null key and the
                // IEnumerable constructor below then throws on the first one.
                if (targetItemType.IsGenericType
                    && targetItemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
                    && typeof(System.Collections.IDictionary).IsAssignableFrom(sourceType))
                {
                    var pairArgs = targetItemType.GetGenericArguments();
                    var dictionaryType = typeof(Dictionary<,>).MakeGenericType(pairArgs);

                    if (destType.IsAssignableFrom(dictionaryType))
                    {
                        var buildDictionary = typeof(Mapper)
                            .GetMethod(nameof(BuildMappedDictionary), BindingFlags.NonPublic | BindingFlags.Static)!
                            .MakeGenericMethod(pairArgs);

                        var built = Expression.Call(buildDictionary, Expression.Convert(sourceParam, typeof(object)));
                        return Expression.Lambda<Func<object, T>>(Expression.Convert(built, destType), sourceParam).Compile();
                    }
                }

                // A destination that is neither an array nor assignable from List<T> used to
                // fall through to the member-init path below, which constructed the collection
                // and populated nothing. A HashSet<string> came back non-null and empty, so the
                // destination looked mapped while every item had been dropped.
                //
                // Most collections take IEnumerable<T>: HashSet, SortedSet, Queue, Stack and
                // ObservableCollection. Collection and ReadOnlyCollection take IList<T>.
                var fromEnumerable = FindCollectionConstructor(destType, targetItemType);

                if (fromEnumerable != null)
                {
                    // Guarded, because a collection constructor can reject the items it is
                    // handed: SortedSet<T> throws when T has no ordering, and this branch is
                    // reached for any destination that is not assignable from List<T>. Before
                    // this branch existed that case produced an empty collection, so letting it
                    // throw would turn silent data loss into a map-time exception, which
                    // PropertyConversion's own rule says is the worse of the two. It degrades
                    // to the destination default and says so through the logger.
                    var built = Expression.Convert(Expression.New(fromEnumerable, call), destType);
                    var build = Expression.Lambda<Func<object, T>>(built, sourceParam).Compile();
                    // Written out here, not in a helper, which would put one more frame in every level.
                    return new Func<object, T>([System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)] (source) =>
                    {
                        try
                        {
                            return build(source);
                        }
                        catch (Exception ex) when (!StopsCall(ex))
                        {
                            Logger?.Invoke(
                                $"[Mapsicle] Could not build {typeof(T).Name} from the mapped items: {ex.Message}. " +
                                "The destination was left at its default.");
                            return default!;
                        }
                    });
                }
            }

            // OPTIMIZATION: Use cached property arrays instead of reflection + LINQ
            var sourceProps = GetCachedReadableProperties(sourceType);

            // --- 1. Parameterless Constructor Path ---
            var memberInit = TryBuildMemberInit(sourceType, destType, typedSource, sourceParam, isSourceVisible);
            if (memberInit != null)
            {
                var body = Charged(WithFilledCollections(
                    WithCopyRegistered(memberInit, sourceParam, sourceType, destType), sourceType, destType, typedSource, ElementFill.Static));
                return Expression.Lambda<Func<object, T>>(body, sourceParam).Compile();
            }

            // --- 2. Constructor / Record Path ---
            var constructed = BuildConstructedDestination(destType, typedSource, sourceProps, BuildNestedMapCall);
            if (constructed != null)
            {
                constructed = WithCopyRegistered(constructed, sourceParam, sourceType, destType);
                return Expression.Lambda<Func<object, T>>(constructed, sourceParam).Compile();
            }

            return Expression.Lambda<Func<object, T>>(Expression.Default(destType), sourceParam).Compile();
        }

        /// <summary>
        /// The untyped door with PreserveReferences on. Its own method, so the door's frame, which
        /// is on the stack once for every level of a graph mapped for the first time, is the same
        /// as without the setting.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | OptimizedFromTheFirstCall)]
        private static T? MapToPreserving<T>(object source)
        {
            var sourceType = source.GetType();
            var destType = typeof(T);
            var key = (sourceType, destType);

            if (!_useLruCache && _mapToCache.TryGetValue(key, out var cached))
            {
                var tracking = DepthTracking(sourceType);
                if (tracking == NoDepth)
                {
                    return source is System.Collections.IEnumerable && Reuses(sourceType, destType)
                        ? MapShared(source, destType, (Func<object, T>)cached)
                        : ((Func<object, T>)cached)(source);
                }
                if (tracking == ChecksInstances && Reuses(sourceType, destType) && Reused(source, destType) is { } copy) return (T)copy;
                if (!IncrementDepth(source, destType, tracking == ChecksInstances)) return default;
                try
                {
                    return Kept(source, destType, EndsStretch() ? RunStretch((Func<object, T>)cached, source) : ((Func<object, T>)cached)(source));
                }
                finally
                {
                    DecrementDepth(source, destType, tracking == ChecksInstances);
                }
            }

            // A collection of elements that can reach their own type is shared like they are.
            bool checksInstances = CanReachItself(sourceType) || (IsCollection(sourceType) && Reuses(sourceType, destType));
            if (checksInstances && Reuses(sourceType, destType) && Reused(source, destType) is { } reused) return (T)reused;
            if (!IncrementDepth(source, destType, checksInstances, NeedsDepthTracking(sourceType))) return default;
            try
            {
                var map = GetOrAddMapToDelegate<T>(key, CompileMapTo<T>);
                return Kept(source, destType, EndsStretch() ? RunStretch(map, source) : map(source));
            }
            finally
            {
                DecrementDepth(source, destType, checksInstances);
            }
        }

        #endregion

        /// <summary>
        /// Builds a destination through its largest public constructor, then sets what the
        /// constructor did not take, or returns null when the type has no public constructor.
        /// </summary>
        /// <remarks>
        /// The nested call is a parameter so that a caller with its own configuration can put its
        /// mapper there instead of this one.
        /// </remarks>
        private static Expression? BuildConstructedDestination(
            Type destType, Expression typedSource, PropertyInfo[] sourceProps,
            Func<Expression, Type, Expression> nestedMapCall, ConstructedMember? memberRule = null)
        {
            // OPTIMIZATION: Find largest constructor without LINQ
            var ctors = destType.GetConstructors();
            System.Reflection.ConstructorInfo? ctor = null;
            int maxParams = -1;
            for (int i = 0; i < ctors.Length; i++)
            {
                var paramCount = ctors[i].GetParameters().Length;
                if (paramCount > maxParams)
                {
                    maxParams = paramCount;
                    ctor = ctors[i];
                }
            }

            if (ctor == null) return null;

            var ctorParams = ctor.GetParameters();
            var rules = MemberResolution.ResolveConstructor(ctor);
            var args = new List<Expression>(ctorParams.Length);
            List<(ParameterExpression Passed, Func<Expression, Expression, Expression> After)>? afters = null;
            for (int paramIdx = 0; paramIdx < ctorParams.Length; paramIdx++)
            {
                var param = ctorParams[paramIdx];
                if (rules[paramIdx].Ignored)
                {
                    args.Add(MemberResolution.OmittedArgument(param, rules[paramIdx]));
                    continue;
                }

                var sourceProp = MemberResolution.FindSourceProperty(
                    sourceProps, rules[paramIdx].SourceName, param.Name ?? string.Empty);

                if (sourceProp != null)
                {
                    var propExp = Expression.Property(typedSource, sourceProp);
                    var value = PropertyConversion.TryBuild(
                        propExp, sourceProp.PropertyType, param.ParameterType, nestedMapCall);
                    if (value != null && memberRule != null)
                    {
                        value = memberRule(param.Name ?? string.Empty, typedSource, propExp, value, out var after);

                        // Kept, in argument order, for a step after construction that the rule
                        // supplies, such as checking that the constructor stored it.
                        if (after != null)
                        {
                            var passed = Expression.Variable(value.Type, param.Name);
                            (afters ??= new()).Add((passed, after));
                            value = Expression.Assign(passed, value);
                        }
                    }
                    args.Add(value ?? Expression.Default(param.ParameterType));
                }
                else
                {
                    args.Add(Expression.Default(param.ParameterType));
                }
            }
            var newExp = Expression.New(ctor, args);
            var body = Charged(CompleteConstructedDestination(
                ctor, newExp, GetCachedWritableProperties(destType), typedSource, sourceProps, nestedMapCall, memberRule));
            if (afters is null) return body;

            var built = Expression.Variable(destType, "built");
            var steps = new List<Expression> { Expression.Assign(built, body) };
            var variables = new List<ParameterExpression> { built };
            foreach (var (passed, after) in afters)
            {
                variables.Add(passed);
                steps.Add(after(built, passed));
            }
            steps.Add(built);
            return Expression.Block(destType, variables, steps);
        }

        /// <summary>
        /// The constructor path of <see cref="MapTo{T}(object)"/> for one pair, with nested members
        /// mapped by <paramref name="nestedMapCall"/>. Null when the pair does not take that path.
        /// </summary>
        /// <remarks>
        /// For the fluent mapper, which used to build such a destination through the core with
        /// every nested member mapped by convention and then map the members its configuration
        /// reaches a second time. Each level of a chain of records was built twice that way, and
        /// the first build of everything below it was thrown away. <paramref name="memberRule"/>
        /// lets that caller apply its own rules for a member to the value the constructor or an
        /// initialiser is given, so a member it leaves out is never mapped.
        /// </remarks>
        internal static Func<object, object?>? BuildConstructingMapper(
            Type sourceType, Type destType, Func<Expression, Type, Expression> nestedMapCall,
            ConstructedMember? memberRule = null)
        {
            if (destType.IsValueType || destType.IsAbstract || destType.IsInterface
                || sourceType.IsValueType || sourceType == typeof(string)
                || typeof(System.Collections.IEnumerable).IsAssignableFrom(destType)
                || destType.GetConstructor(Type.EmptyTypes) != null)
            {
                return null;
            }

            DynamicCodeGuard.EnsureSupported(sourceType, destType);
            var sourceParam = Expression.Parameter(typeof(object), "source");
            var typedSource = Expression.Convert(sourceParam, sourceType);

            var body = BuildConstructedDestination(
                destType, typedSource, GetCachedReadableProperties(sourceType), nestedMapCall, memberRule);
            if (body is null) return null;

            return Expression.Lambda<Func<object, object?>>(Expression.Convert(body, typeof(object)), sourceParam).Compile();
        }

        /// <summary>
        /// Replaces the value a constructed destination's member is given: the member's name, the
        /// typed source, the source member read, and the value mapped from it.
        /// </summary>
        /// <remarks>
        /// For a constructor argument, <paramref name="after"/> can name a step to run once the
        /// destination is built, given the destination and the value the constructor was passed.
        /// A constructor does not have to store what it takes.
        /// </remarks>
        internal delegate Expression ConstructedMember(
            string member, Expression source, Expression sourceValue, Expression mapped,
            out Func<Expression, Expression, Expression>? after);

        #region Map - Update Existing

        /// <summary>
        /// Maps properties from the source object to an existing destination object.
        /// </summary>
        public static TDestination Map<TDestination>(this object? source, TDestination destination)
        {
            if (source is null || destination is null) return destination;

            var key = (source.GetType(), typeof(TDestination));
            var map = GetOrAddMapDelegate(key, k => BuildInPlaceMapper(k.Item1, k.Item2, null));

            // The destination is not a level, so each member starts at depth zero: the call holds
            // one object count for all of them.
            var held = HoldCall();
            try
            {
                // The caller built the destination, so everything under it is counted.
                if (!typeof(TDestination).IsValueType)
                {
                    if (held && _preserving) KeepRoot(source, destination, typeof(TDestination));
                    map(source, destination);
                    return destination;
                }

                // A struct destination is copied into a box to be written, so the box is what holds
                // the result. Returning the argument returned the untouched original:
                // Map(new Point()) came back all zeros with nothing thrown.
                object boxed = destination;
                map(source, boxed);
                return (TDestination)boxed;
            }
            finally
            {
                if (held) ReleaseCall();
            }
        }

        /// <summary>
        /// The in-place mapping delegate for one pair, optionally skipping named members.
        /// </summary>
        /// <remarks>
        /// Deliberately internal and deliberately returning the delegate rather than doing the
        /// map. The first attempt at this was a public <c>Map(source, destination, excluded)</c>
        /// overload, which had to turn the member names into a cache key on every call: an array,
        /// a lowercased string per name and a joined string, per map. It made the caller it was
        /// written for three times slower and quadrupled its allocation. Handing back the delegate
        /// lets the caller resolve once and keep it, which is the only way to use this well, so it
        /// is the only way it is offered.
        ///
        /// <c>Mapsicle.Fluent</c> is the caller: it writes some members itself and would rather
        /// the convention pass did not compute them first.
        /// </remarks>
        internal static Action<object, object> GetInPlaceMapper(
            Type sourceType, Type destType, IReadOnlyCollection<string>? excludedMembers)
        {
            if (excludedMembers is null || excludedMembers.Count == 0)
            {
                return GetOrAddMapDelegate((sourceType, destType), k => BuildInPlaceMapper(k.Item1, k.Item2, null));
            }

            var key = (sourceType, destType, ExclusionKey(excludedMembers));
            return _excludingMapCache.GetOrAdd(key, k => BuildInPlaceMapper(k.Item1, k.Item2, excludedMembers));
        }

        private static readonly ConcurrentDictionary<(Type, Type, string), Action<object, object>> _excludingMapCache = new();

        /// <summary>
        /// A stable key for a set of member names, independent of the order they arrived in.
        /// </summary>
        private static string ExclusionKey(IReadOnlyCollection<string> excludedMembers)
        {
            var names = new string[excludedMembers.Count];
            var i = 0;
            foreach (var name in excludedMembers) names[i++] = name.ToLowerInvariant();
            Array.Sort(names, StringComparer.Ordinal);
            return string.Join("\u001f", names);
        }

        private static Action<object, object> BuildInPlaceMapper(
            Type sourceType, Type destType, IReadOnlyCollection<string>? excludedMembers) =>
            BuildInPlaceMapper(sourceType, destType, excludedMembers, BuildNestedMapCall, ElementFill.Static);

        /// <summary>
        /// Builds the in-place mapping delegate for one pair, optionally skipping named members.
        /// </summary>
        /// <remarks>
        /// <c>MapperInstance</c> builds its in-place maps here too, passing its own nested map call.
        /// It used to have its own copy, which had no flattening, no public fields and no getter-only
        /// collections, so the same <c>Map(existing)</c> filled three fewer kinds of member through
        /// the factory than through the static mapper.
        /// </remarks>
        internal static Action<object, object> BuildInPlaceMapper(
            Type sourceType, Type destType, IReadOnlyCollection<string>? excludedMembers,
            Func<Expression, Type, Expression> buildNestedMap, ElementFill fill)
        {
            DynamicCodeGuard.EnsureSupported(sourceType, destType);
            var sourceParam = Expression.Parameter(typeof(object), "source");
            var destParam = Expression.Parameter(typeof(object), "destination");

            var typedSource = Expression.Convert(sourceParam, sourceType);

            // Unbox, not Convert, for a struct: Convert copies the value out of the box, so every
            // assignment below wrote to a temporary and the caller's box never changed.
            var typedDest = destType.IsValueType
                ? Expression.Unbox(destParam, destType)
                : (Expression)Expression.Convert(destParam, destType);

            var sourceProps = GetCachedReadableProperties(sourceType);
            var destProps = GetCachedWritableProperties(destType);
            var assignments = new List<Expression>(destProps.Length);

            HashSet<string>? excluded = null;
            if (excludedMembers is { Count: > 0 })
            {
                excluded = new HashSet<string>(excludedMembers, StringComparer.OrdinalIgnoreCase);
            }

            for (int i = 0; i < destProps.Length; i++)
            {
                var destProp = destProps[i];
                if (excluded != null && excluded.Contains(destProp.Name)) continue;
                if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)) continue;

                if (sourceProp != null)
                {
                    var propExp = Expression.Property(typedSource, sourceProp);
                    var destPropExp = Expression.Property(typedDest, destProp);

                    var value = PropertyConversion.TryBuild(
                        propExp, sourceProp.PropertyType, destProp.PropertyType, buildNestedMap);

                    if (value != null)
                    {
                        assignments.Add(Expression.Assign(destPropExp, value));
                    }
                }
                else if (TryBindFlattenedPath(destProp, sourceProps, typedSource) is MemberAssignment flattened)
                {
                    // The constructing maps flattened and this one did not, so CustomerName filled
                    // from Customer.Name on MapTo and stayed empty on Map(existing), which is the
                    // call people use to update an entity from a request.
                    assignments.Add(Expression.Assign(Expression.Property(typedDest, destProp), flattened.Expression));
                }
            }

            // A setterless collection cannot be assigned, so the in-place map fills it the same way
            // the constructing maps do, or mapping onto an existing object would silently skip it.
            foreach (var (dest, source) in FindFieldMembers(sourceType, destType))
            {
                if (excluded != null && excluded.Contains(dest.Name)) continue;

                assignments.Add(Expression.Assign(
                    Expression.MakeMemberAccess(typedDest, dest),
                    Expression.MakeMemberAccess(typedSource, source)));
            }

            foreach (var (destProp, sourceProp, sourceItem, destItem) in FindFillableCollections(sourceType, destType))
            {
                if (excluded != null && excluded.Contains(destProp.Name)) continue;

                var copy = typeof(PropertyConversion)
                    .GetMethod(nameof(PropertyConversion.CopyInto), BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public)!
                    .MakeGenericMethod(sourceItem, destItem);

                // TypeAs for the same reason as the other call site: the declared type is all the
                // eligibility test can see, and a hard cast on a value that is not an ICollection<T>
                // throws from inside the compiled delegate.
                assignments.Add(Expression.Call(
                    copy,
                    Expression.Property(typedSource, sourceProp),
                    Expression.TypeAs(Expression.Property(typedDest, destProp), typeof(ICollection<>).MakeGenericType(destItem)),
                    Expression.Constant(fill, typeof(ElementFill))));
            }

            if (assignments.Count == 0)
            {
                return (s, d) => { };
            }

            var block = Expression.Block(assignments);
            return Expression.Lambda<Action<object, object>>(block, sourceParam, destParam).Compile();
        }

        #endregion

        #region MapTo<T> - Collection

        /// <summary>
        /// High-performance strongly-typed collection mapping. Use when source type is known at compile time.
        /// </summary>
        public static List<TDest> MapTo<TSource, TDest>(this IEnumerable<TSource>? source)
        {
            if (source is null) return new List<TDest>();

            // Each item starts at depth zero, so the list holds one object count for all of them.
            var held = HoldCall();
            try
            {
                return MapTypedList<TSource, TDest>(source, nested: !held);
            }
            finally
            {
                if (held) ReleaseCall();
            }
        }

        private static List<TDest> MapTypedList<TSource, TDest>(IEnumerable<TSource> source, bool nested)
        {
            // Pre-allocate with capacity hint
            List<TDest> result;
            if (source is ICollection<TSource> collection)
            {
                result = new List<TDest>(collection.Count);
            }
            else if (source is System.Collections.ICollection legacyCollection)
            {
                result = new List<TDest>(legacyCollection.Count);
            }
            else
            {
                result = new List<TDest>();
            }

            RegisterList(source, typeof(List<TDest>), result, nested);
            return FillTypedList(source, result);
        }

        private static List<TDest> FillTypedList<TSource, TDest>(IEnumerable<TSource> source, List<TDest> result)
        {
            // Read entry once for thread-safe access
            var entry = TypedMapperCache<TSource, TDest>.Entry;
            if (entry == null)
            {
                // Initialize on first non-null item
                using var enumerator = source.GetEnumerator();
                while (enumerator.MoveNext())
                {
                    var first = enumerator.Current;
                    if (first is null)
                    {
                        ChargeElement();
                        result.Add(default!);
                        continue;
                    }
                    // This will initialize the cache
                    var firstMark = _objectsInCall;
                    result.Add(first.MapTo<TSource, TDest>()!);
                    ChargeUnbuilt(firstMark);

                    // Null again if a trim or clear on another thread reset the pair after the map
                    // above stored it. Under a small MaxCacheSize that dereferenced null below.
                    entry = TypedMapperCache<TSource, TDest>.Entry;
                    // Now process remaining with fast path
                    // (route through MapTo when depth tracking is required so cyclic items can't overflow the stack)
                    while (enumerator.MoveNext())
                    {
                        var item = enumerator.Current;
                        if (item is null)
                        {
                            ChargeElement();
                            result.Add(default!);
                        }
                        else
                        {
                            var mark = _objectsInCall;
                            result.Add(entry is null || entry.RequiresDepthTracking ? item.MapTo<TSource, TDest>()! : entry.CompiledMapper(item)!);
                            ChargeUnbuilt(mark);
                        }
                    }
                    return result;
                }
                return result;
            }

            // Fast path - mapper already cached
            // (route through MapTo when depth tracking is required so cyclic items can't overflow the stack)
            var mapper = entry.CompiledMapper;
            bool trackDepth = entry.RequiresDepthTracking;
            foreach (var item in source)
            {
                if (item is null)
                {
                    ChargeElement();
                    result.Add(default!);
                }
                else
                {
                    var mark = _objectsInCall;
                    result.Add(trackDepth ? item.MapTo<TSource, TDest>()! : mapper(item)!);
                    ChargeUnbuilt(mark);
                }
            }
            return result;
        }

        /// <summary>
        /// Maps a collection of objects to a List of type T.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
        public static List<T> MapTo<T>(this System.Collections.IEnumerable? source)
        {
            if (source is null) return new List<T>();

            // Each item may start at depth zero, so the list holds one object count for all of them.
            var held = HoldCall();
            try
            {
                return MapUntypedList<T>(source, nested: !held);
            }
            finally
            {
                if (held) ReleaseCall();
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
        private static List<T> MapUntypedList<T>(System.Collections.IEnumerable source, bool nested)
        {
            // Reference arrays and List<T> are the overwhelmingly common shapes, and enumerating
            // either through the non-generic IEnumerable boxes its struct enumerator and pays two
            // interface calls per item. That was measurable against AutoMapper, which compiles a
            // typed loop. Both fast paths below run the exact same MapItems loop, only the cursor
            // feeding it changes. The gates are deliberately narrow: an arbitrary IList may index
            // in O(n), a multi-dimension or non-zero-based array throws from the IList indexer,
            // and both still enumerate fine on the general path.
            if (source is object[] array)
            {
                var result = new List<T>(array.Length);
                RegisterList(source, typeof(List<T>), result, nested);
                var cursor = new ArrayCursor(array);
                MapItems(ref cursor, result, source);
                return result;
            }

            if (source is System.Collections.IList list && IsGenericList(source.GetType()))
            {
                // A list this call shares is registered before it is filled, which the compiled
                // loop, building its own, cannot do.
                var compiled = _preserving && (!nested || IsOwnStep(source, typeof(List<T>))) ? null : GetCompiledListLoop<T>(source.GetType());
                if (compiled?.Loop is Func<object, List<T>> loop)
                {
                    if (!compiled.NeedsDepth)
                    {
                        return loop(source);
                    }

                    // Mapping a collection is one level of nesting however many items it holds, so
                    // depth is taken once here rather than per element. When it cannot be taken, the
                    // list is already being mapped further up, and the existing loop below runs
                    // instead: it already produces the right thing there, and that edge is not worth
                    // a second implementation.
                    if (EnterItems<T>(source))
                    {
                        try
                        {
                            return loop(source);
                        }
                        finally
                        {
                            LeaveItems<T>(source);
                        }
                    }
                }

                var result = new List<T>(list.Count);
                RegisterList(source, typeof(List<T>), result, nested);
                var cursor = new ListCursor(list);
                MapItems(ref cursor, result, source);
                return result;
            }

            return MapEnumerated<T>(source, nested);
        }

        /// <summary>
        /// A compiled list loop and whether its element type needs the collection to hold depth.
        /// </summary>
        private sealed class ListLoop
        {
            internal readonly Delegate? Loop;
            internal readonly bool NeedsDepth;

            internal ListLoop(Delegate? loop, bool needsDepth)
            {
                Loop = loop;
                NeedsDepth = needsDepth;
            }
        }

        private static readonly ConcurrentDictionary<(Type, Type), ListLoop> _listLoopCache = new();

        /// <summary>
        /// A loop over a <see cref="List{T}"/> with the element mapping compiled into it, or null
        /// when this pair is not a shape that can be inlined.
        /// </summary>
        /// <remarks>
        /// Mapping a hundred element list spent about a fifth of its time on the loop rather than
        /// on the mapping. Seven loop shapes were measured in one process on both architectures
        /// before this one was written: indexing the typed list instead of the non-generic IList
        /// won nothing, writing through CollectionsMarshal instead of Add won nothing, and the
        /// library's own typed collection API was slower than the untyped one. What won was
        /// compiling the loop, on x64 by 20 percent and on arm64 by 21.
        ///
        /// The per element runtime type check stays. A list declared List&lt;Animal&gt; may hold a
        /// Dog and then a Cat, and applying Dog's mapping to the Cat throws from inside a compiled
        /// lambda. An element whose type does not match goes back through the single object entry
        /// point, which is also what happens for a shape this cannot inline at all.
        /// </remarks>
        private static ListLoop? GetCompiledListLoop<TDest>(Type listType)
        {
            // The bound cache exists to limit retained delegates, and a second unbounded cache
            // beside it would defeat that.
            if (_useLruCache) return null;

            // The loop is an expression tree over List<T>.Count and its indexer, and under NativeAOT
            // the trimmer removes that metadata: every declared pair mapped as a list threw
            // ArgumentNullException naming 'property'. The fallback loop maps each element through
            // the object entry point, which serves the generated mapper without building anything.
            if (!DynamicCodeGuard.IsSupported) return null;

            // Keyed on the concrete List<T> rather than its element, because reaching the element
            // means GetGenericArguments, which allocates a Type[] every call. That is 16 bytes per
            // map on a path whose whole budget is the destinations and the list.
            return _listLoopCache.GetOrAdd(
                (listType, typeof(TDest)), key => BuildCompiledListLoop<TDest>(key.Item1));
        }

        private static ListLoop BuildCompiledListLoop<TDest>(Type listType)
        {
            var elementType = listType.GetGenericArguments()[0];

            // A generated mapper is a delegate, not an expression, so there is nothing to inline and
            // inlining what the builder would have produced would ignore it. Standing aside entirely
            // was the first answer and it cost more than it saved: the fallback loop is generic over
            // its cursor and checks the runtime type per element, which measured a hundred element
            // collection at 5,338 ns against 4,311 for the same shape ungenerated. The loop is still
            // built, and its body calls the generated delegate instead of inlining an expression.
            var generated = GeneratedElementMapper<TDest>(elementType);

            // Depth is taken once for the whole collection rather than per element, which is what
            // the existing loop does and why this only needs to know whether to take it. Refusing
            // these outright was the first attempt and it excluded almost everything worth
            // optimising: any element type holding a nested reference answers yes, which is most
            // DTOs, including the one the performance claim is measured on.
            var needsDepth = NeedsDepthTracking(elementType);

            if (!elementType.IsVisible || elementType.IsValueType) return new ListLoop(null, needsDepth);

            // An element that can lead back to itself is entered one instance at a time, so a list
            // that holds one of its own ancestors stops there. The inlined body enters nothing.
            if (CanReachItself(elementType)) return new ListLoop(null, needsDepth);

            // A declared element type nothing can actually be leaves every element failing the
            // runtime type check and taking the fallback, one entry point call each. List<object>
            // measured 10.9x slower that way than List<T>, and List<object> is the shape this
            // library exists for: items whose types are only known at runtime. The existing loop
            // resolves against the first element's runtime type instead, which is right for these.
            if (elementType == typeof(object) || elementType.IsAbstract || elementType.IsInterface)
            {
                return new ListLoop(null, needsDepth);
            }

            var destType = typeof(TDest);

            // The single object builder tries a direct conversion, then a collection destination,
            // then a dictionary, then a constructor taking IEnumerable, and only then a member
            // initialiser. Inlining the member initialiser without those means claiming pairs it
            // would never have reached. List<List<Src>> to List<Dst> is the one that showed it:
            // the destination element is itself a list, and a member initialiser for a list maps
            // its properties rather than its contents, so every inner list came back empty and
            // nothing was raised.
            if (generated is null
                && (destType.IsValueType
                    || destType == typeof(string)
                    || typeof(System.Collections.IEnumerable).IsAssignableFrom(destType)
                    || destType.GetConstructor(Type.EmptyTypes) is null))
            {
                return new ListLoop(null, needsDepth);
            }

            // A destination the element can simply be assigned to is handed over as-is by the
            // conversion cascade, not rebuilt member by member. Constructing a new one here would
            // return a copy where the library returns the same reference.
            if (generated is null && destType.IsAssignableFrom(elementType))
            {
                return new ListLoop(null, needsDepth);
            }

            var sourceParam = Expression.Parameter(typeof(object), "source");
            var list = Expression.Variable(listType, "list");
            var result = Expression.Variable(typeof(List<TDest>), "result");
            var index = Expression.Variable(typeof(int), "i");
            var count = Expression.Variable(typeof(int), "count");
            var item = Expression.Variable(elementType, "item");
            var charged = Expression.Variable(typeof(bool), "charged");
            var done = Expression.Label("done");

            Expression OwnCharge(string method) => Expression.IfThen(Expression.Not(charged), Call(method));

            static MethodCallExpression Call(string method, params Expression[] arguments) =>
                Expression.Call(typeof(Mapper).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!, arguments);

            Expression mapped;
            if (generated != null)
            {
                mapped = Expression.Invoke(
                    Expression.Constant(generated, typeof(Func<object, TDest>)),
                    Expression.Convert(item, typeof(object)));
            }
            else
            {
                var memberInit = TryBuildMemberInit(elementType, destType, item, Expression.Convert(item, typeof(object)), true);
                if (memberInit is null) return new ListLoop(null, needsDepth);
                if (!destType.IsAssignableFrom(memberInit.Type)) return new ListLoop(null, needsDepth);

                // Filled as the single object builder fills it: without this a collection with no
                // setter, and every public field, came back empty from a list of more than one.
                var filled = WithFilledCollections(memberInit, elementType, destType, item, ElementFill.Static);
                mapped = Expression.Convert(Expression.Block(filled.Type, OwnCharge(nameof(ChargeBuilt)), filled), typeof(TDest));
            }

            // Each inlined element is built and counts one, and so does a null, together or one by one.
            // The odd element out is counted by its own map, or after it if that counted nothing.
            var fallback = Expression.Call(
                typeof(Mapper).GetMethod(nameof(MapUnbuiltElement), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(destType),
                Expression.Convert(item, typeof(object)), charged);

            // A sealed element type has no derived types, so every non-null element is exactly it
            // and the check can only ever be true.
            Expression matched = elementType.IsSealed
                ? mapped
                : Expression.Condition(
                    Expression.Equal(
                        Expression.Call(item, typeof(object).GetMethod(nameof(GetType))!),
                        Expression.Constant(elementType, typeof(Type))),
                    mapped,
                    fallback);

            var perItem = Expression.Condition(
                Expression.ReferenceEqual(item, Expression.Constant(null, elementType)),
                Expression.Block(
                    OwnCharge(nameof(ChargeElement)),
                    Expression.Default(typeof(TDest))),
                matched);

            var body = Expression.Block(
                new[] { list, result, index, count, charged },
                Expression.Assign(list, Expression.Convert(sourceParam, listType)),
                Expression.Assign(count, Expression.Property(list, listType.GetProperty("Count")!)),
                Expression.Assign(result, Expression.New(
                    typeof(List<TDest>).GetConstructor(new[] { typeof(int) })!, count)),
                Expression.Assign(index, Expression.Constant(0)),
                // A generated mapper counts what it builds itself.
                Expression.Assign(charged, generated is null ? Call(nameof(ChargeTogether), count) : Expression.Constant(false)),
                Expression.TryFinally(
                    Expression.Loop(
                        Expression.IfThenElse(
                            Expression.LessThan(index, count),
                            Expression.Block(
                                new[] { item },
                                Expression.Assign(item,
                                    Expression.MakeIndex(list, listType.GetProperty("Item"), new Expression[] { index })),
                                Expression.Call(result, typeof(List<TDest>).GetMethod(nameof(List<TDest>.Add))!, perItem),
                                Expression.PostIncrementAssign(index)),
                            Expression.Break(done)),
                        done),
                    Expression.IfThen(
                        Expression.AndAlso(charged, Expression.LessThan(index, count)),
                        Call(nameof(ReturnCharge), Expression.Subtract(Expression.Subtract(count, index), Expression.Constant(1))))),
                result);

            return new ListLoop(
                Expression.Lambda<Func<object, List<TDest>>>(body, sourceParam).Compile(), needsDepth);
        }

        /// <summary>
        /// Compiled list loops that were actually built, for <see cref="CacheInfo"/>.
        /// </summary>
        /// <remarks>
        /// Null entries are the pairs this cannot inline, remembered so the decision is not retaken
        /// on every map. They are not delegates and are not counted as such.
        /// </remarks>
        private static int CompiledListLoopCount()
        {
            var built = 0;
            foreach (var entry in _listLoopCache)
            {
                if (entry.Value.Loop != null) built++;
            }
            return built;
        }

        private static bool IsGenericList(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);

        private static List<T> MapEnumerated<T>(System.Collections.IEnumerable source, bool nested)
        {
            List<T> result;
            if (source is System.Collections.ICollection collection)
            {
                result = new List<T>(collection.Count);
            }
            else
            {
                result = new List<T>();
            }

            RegisterList(source, typeof(List<T>), result, nested);
            var enumerator = source.GetEnumerator();
            try
            {
                var cursor = new EnumeratorCursor(enumerator);
                MapItems(ref cursor, result, source);
            }
            finally
            {
                (enumerator as IDisposable)?.Dispose();
            }
            return result;
        }

        /// <summary>Whether the map now running is this instance's own entry on the path.</summary>
        private static bool IsOwnStep(object source, Type destination) =>
            _stepsOnPath is { Count: > 0 } steps && steps.ContainsKey(new PathStep(source, destination));

        private interface IItemCursor
        {
            bool MoveNext();
            object? Current { get; }
        }

        private struct ListCursor : IItemCursor
        {
            private readonly System.Collections.IList _list;
            private readonly int _count;
            private int _index;

            public ListCursor(System.Collections.IList list)
            {
                _list = list;
                _count = list.Count;
                _index = -1;
            }

            public bool MoveNext() => ++_index < _count;
            public object? Current => _list[_index];
        }

        private struct ArrayCursor : IItemCursor
        {
            private readonly object?[] _items;
            private int _index;

            public ArrayCursor(object?[] items)
            {
                _items = items;
                _index = -1;
            }

            public bool MoveNext() => ++_index < _items.Length;
            public object? Current => _items[_index];
        }

        private struct EnumeratorCursor : IItemCursor
        {
            private readonly System.Collections.IEnumerator _enumerator;

            public EnumeratorCursor(System.Collections.IEnumerator enumerator) => _enumerator = enumerator;

            public bool MoveNext() => _enumerator.MoveNext();
            public object? Current => _enumerator.Current;
        }

        private static void MapItems<T, TCursor>(ref TCursor cursor, List<T> result, object source)
            where TCursor : struct, IItemCursor
        {
            Type? itemType = null;
            Func<object, T>? cachedMapper = null;
            bool depthHeld = false;

            // Set when the items can lead back to their own type. Each one then goes through the
            // entry point, which checks the instance, and the loop holds no level of its own.
            bool perItem = false;

            try
            {
                // Resolution phase: walk items until the item delegate is cached and the depth
                // decision is made, then drop into the warm loop below, whose body carries only
                // the checks that can still change the answer. The two flags this phase settles
                // used to be re-tested on every item of the warm loop. Under the LRU
                // configuration every item stays on this path, as it always has.
                while (cursor.MoveNext())
                {
                    var item = cursor.Current;
                    if (item is null)
                    {
                        ChargeElement();
                        result.Add(default!);
                        continue;
                    }

                    var mark = _objectsInCall;
                    itemType = item.GetType();
                    var key = (itemType, typeof(T));
                    bool alreadyMapped = false;

                    // OPTIMIZATION: Direct cache access
                    if (!_useLruCache && _mapToCache.TryGetValue(key, out var cached))
                    {
                        cachedMapper = (Func<object, T>)cached;
                    }
                    else
                    {
                        // Fall back to single-item MapTo which will cache the delegate. This
                        // adds the item, so it must not be mapped again by the loop body below.
                        result.Add(MapToHere<T>(item)!);
                        alreadyMapped = true;
                        ChargeUnbuilt(mark);

                        // Now get the cached delegate for subsequent items
                        if (!_useLruCache && _mapToCache.TryGetValue(key, out cached))
                        {
                            cachedMapper = (Func<object, T>)cached;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    // Depth is taken once for the whole collection, not once per element.
                    // Mapping a collection is one level of nesting however many items it holds,
                    // and every item starts from the same depth either way, so the cycle
                    // ceiling is unchanged. Per item this used to cost an IncrementDepth, a
                    // try/finally and a DecrementDepth, on a loop body of about twenty
                    // nanoseconds.
                    // With PreserveReferences on, a collection item reached twice is one list, which
                    // only the entry point knows.
                    perItem = CanReachItself(itemType) || (_preserving && Reuses(itemType, typeof(T)));

                    if (!perItem && NeedsDepthTracking(itemType))
                    {
                        if (!EnterItems<T>(source))
                        {
                            // This collection is already being mapped further up, a cycle: the rest
                            // of it degrades to defaults. Checked by the collection, because with no
                            // instance to check every list past the ceiling was taken for a cycle
                            // and its items were lost.
                            if (!alreadyMapped) result.Add(default!);
                            ChargeUnbuilt(mark);
                            while (cursor.MoveNext())
                            {
                                ChargeElement();
                                result.Add(default!);
                            }
                            return;
                        }
                        depthHeld = true;
                    }

                    if (!alreadyMapped)
                    {
                        result.Add(perItem ? MapToHere<T>(item)! : cachedMapper(item)!);
                        ChargeUnbuilt(mark);
                    }
                    break;
                }

                // Empty, all nulls, or the LRU path mapped everything above.
                if (cachedMapper is null)
                {
                    return;
                }

                while (cursor.MoveNext())
                {
                    var item = cursor.Current;
                    if (item is null)
                    {
                        ChargeElement();
                        result.Add(default!);
                        continue;
                    }

                    // The cached delegate is compiled for exactly one runtime type, and its first
                    // instruction is a cast to that type. A collection declared List<Animal> may hold a
                    // Dog and then a Cat, in which case applying Dog's delegate to the Cat threw
                    // InvalidCastException from inside the compiled lambda. Fall back to the per-item
                    // path for the odd item out; the homogeneous case, which is nearly all of them,
                    // still pays only one reference comparison.
                    var mark = _objectsInCall;
                    result.Add(perItem || item.GetType() != itemType ? MapToHere<T>(item)! : cachedMapper(item)!);
                    ChargeUnbuilt(mark);
                }

            }
            finally
            {
                if (depthHeld)
                {
                    LeaveItems<T>(source);
                }
            }
        }

        /// <summary>
        /// Maps a collection of objects to an array of type T.
        /// </summary>
        public static T[] MapToArray<T>(this System.Collections.IEnumerable? source)
        {
            return source.MapTo<T>().ToArray();
        }

        #endregion

        #region Dictionary Mapping

        /// <summary>
        /// Converts an object to a Dictionary with property names as keys.
        /// </summary>
        public static Dictionary<string, object?> ToDictionary(this object? source)
        {
            if (source is null) return new Dictionary<string, object?>();

            var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            var props = GetCachedProperties(source.GetType())
                .Where(p => p.GetGetMethod() != null);

            foreach (var prop in props)
            {
                if (prop.GetCustomAttribute<IgnoreMapAttribute>() != null) continue;
                dict[prop.Name] = prop.GetValue(source);
            }

            return dict;
        }

        /// <summary>
        /// Maps a dictionary to an object of type T.
        /// </summary>
        /// <remarks>
        /// This overload had <c>where T : new()</c>. C# checks a constraint when it picks an
        /// overload, so a dictionary mapped into a positional record or a type with <c>required</c>
        /// members silently bound to the <c>IEnumerable</c> overload and returned a
        /// <c>List&lt;T&gt;</c> holding one object built from a key value pair. Without the
        /// constraint it binds, and a type with no parameterless constructor is built through the
        /// public constructor with the most parameters, matched to keys by name. Among constructors
        /// tied on parameter count, the one whose parameter names match the most dictionary keys
        /// wins, then the one whose parameter type names sort first, so the choice does not depend
        /// on reflection order. A constructor parameter with no matching key, or a value that does
        /// not convert, gets the default of its type.
        /// </remarks>
        public static T? MapTo<T>(this IDictionary<string, object?>? source)
        {
            if (source is null) return default;

            // A door like the others: a setter or constructor that maps shares this call's count.
            // The object built from the dictionary is its root, not counted when it is plain.
            var held = HoldCall();
            try
            {
                if (held && IsPlainType(typeof(T))) _freeCount = 1;
                return MapDictionary<T>(source);
            }
            finally
            {
                if (held) ReleaseCall();
            }
        }

        private static T? MapDictionary<T>(IDictionary<string, object?> source)
        {
            DynamicCodeGuard.EnsureDictionarySupported(typeof(T));

            // Build case-insensitive lookup once
            var lookup = new Dictionary<string, object?>(source.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in source) lookup[kvp.Key] = kvp.Value;

            var dest = CreateFromDictionary<T>(lookup, out var constructed);
            if (dest is null) return default;

            var destProps = GetCachedWritableProperties(typeof(T));

            // Boxed once. SetValue on a struct writes to the box it is handed, so passing the value
            // each time wrote every property to a throwaway copy.
            object boxed = dest!;

            foreach (var prop in destProps)
            {
                if (prop.GetCustomAttribute<IgnoreMapAttribute>() != null) continue;
                if (constructed != null && constructed.Contains(prop.Name)) continue;

                var mapFromAttr = prop.GetCustomAttribute<MapFromAttribute>();
                string key = mapFromAttr?.SourcePropertyName ?? prop.Name;

                if (lookup.TryGetValue(key, out var value) && value != null)
                {
                    try
                    {
                        if (TryConvertDictionaryValue(value, prop.PropertyType, out var converted))
                        {
                            prop.SetValue(boxed, converted);
                        }
                        else
                        {
                            Logger?.Invoke(
                                $"[Mapsicle] Dropped '{prop.Name}': a {value.GetType().Name} is not a {prop.PropertyType.Name}. " +
                                "Set Mapper.CoerceDictionaryValues to parse values of the wrong type.");
                        }
                    }
                    catch (Exception ex) when (!StopsCall(ex))
                    {
                        Logger?.Invoke($"[Mapsicle] Type conversion failed for property '{prop.Name}': {ex.Message}");
                    }
                }
            }

            return (T)boxed;
        }

        #endregion

        #region Private Helpers

        /// <summary>
        /// Creates the destination for the dictionary entry point: the parameterless constructor when
        /// there is one, otherwise the public constructor chosen as the dictionary entry point documents.
        /// </summary>
        /// <param name="lookup">The dictionary, keyed without regard to case.</param>
        /// <param name="constructed">Names of the members the constructor call already supplied.</param>
        private static T? CreateFromDictionary<T>(Dictionary<string, object?> lookup, out HashSet<string>? constructed)
        {
            constructed = null;
            var type = typeof(T);

            if (type.IsValueType || type.GetConstructor(Type.EmptyTypes) != null)
            {
                ChargeBuilt();
                return Activator.CreateInstance<T>();
            }

            if (type.IsAbstract || type.IsInterface) return default;

            // Most parameters, then the most parameter names present as keys, then parameter type
            // names in ordinal order, so two equal candidates never depend on reflection order.
            var ctor = type.GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
                .ThenByDescending(c => c.GetParameters().Count(p => p.Name != null && lookup.ContainsKey(p.Name)))
                .ThenBy(c => string.Join(",", c.GetParameters().Select(p => p.ParameterType.FullName ?? p.ParameterType.Name)), StringComparer.Ordinal)
                .FirstOrDefault();

            if (ctor is null) return default;

            var parameters = ctor.GetParameters();
            var rules = _constructorRuleCache.GetOrAdd(ctor, c => MemberResolution.ResolveConstructor(c));
            var args = new object?[parameters.Length];
            constructed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var name = parameter.Name ?? string.Empty;

                // An ignored member is not read from the dictionary at all. It gets what the
                // constructor would get with the argument left out. Any other is read under the
                // key its [MapFrom] names, as the setters of this entry point read theirs.
                var ignored = rules[i].Ignored;
                object? converted = rules[i].Omitted;

                if (!ignored && lookup.TryGetValue(rules[i].SourceName, out var value) && value != null
                    && TryConvertDictionaryValue(value, parameter.ParameterType, out var ok))
                {
                    converted = ok;
                }
                else if (converted is null
                    && parameter.ParameterType.IsValueType && Nullable.GetUnderlyingType(parameter.ParameterType) is null)
                {
                    converted = MemberResolution.ZeroOf(parameter.ParameterType);
                }

                args[i] = converted;
                constructed.Add(name);
            }

            ChargeBuilt();
            try
            {
                return (T)ctor.Invoke(args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        /// <summary>
        /// The dictionary entry point's conversion decision, matching what the compiled paths allow.
        /// </summary>
        /// <remarks>
        /// The compiled paths decide from declared types and emit an expression. Here the value is
        /// already boxed and only its runtime type is known, so the mechanism has to differ. Which
        /// pairs are permitted must not: the widening table is asked for rather than restated, since
        /// a second copy of that table is exactly the drift PropertyConversion exists to prevent.
        /// </remarks>
        private static bool TryConvertDictionaryValue(object value, Type targetType, out object? converted)
        {
            converted = null;
            var valueType = value.GetType();
            var targetUnderlying = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (targetType.IsAssignableFrom(valueType) || targetUnderlying.IsAssignableFrom(valueType))
            {
                converted = value;
                return true;
            }

            if (targetType == typeof(string))
            {
                converted = value is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                    : value.ToString();
                return true;
            }

            if (valueType.IsEnum && PropertyConversion.IsEnumToIntegerAllowed(valueType, targetUnderlying))
            {
                converted = Convert.ChangeType(value, targetUnderlying, CultureInfo.InvariantCulture);
                return true;
            }

            if (targetUnderlying.IsEnum && valueType == typeof(int))
            {
                converted = Enum.ToObject(targetUnderlying, value);
                return true;
            }

            if (PropertyConversion.IsLosslessNumericWidening(valueType, targetUnderlying))
            {
                converted = Convert.ChangeType(value, targetUnderlying, CultureInfo.InvariantCulture);
                return true;
            }

            if (CoerceDictionaryValues
                && value is IConvertible
                && typeof(IConvertible).IsAssignableFrom(targetUnderlying))
            {
                converted = Convert.ChangeType(value, targetUnderlying, CultureInfo.InvariantCulture);
                return true;
            }

            return false;
        }


        /// <summary>
        /// Builds a dictionary destination by mapping each key and value separately.
        /// </summary>
        /// <remarks>
        /// A dictionary enumerates as <c>KeyValuePair&lt;TKey, TValue&gt;</c>, which is a struct
        /// whose properties are read only, so mapping the pair as if it were an object produces a
        /// default pair with a null key. Feeding those to <c>Dictionary(IEnumerable&lt;...&gt;)</c>
        /// throws <c>ArgumentNullException</c> on the first one, which would turn a mapping the
        /// caller got no result from into an exception at map time. Keys and values are mapped
        /// individually instead.
        ///
        /// A key that maps to null is skipped rather than throwing, matching what the rest of the
        /// mapper does with a value it cannot produce.
        /// </remarks>
        internal static Dictionary<TKey, TValue> BuildMappedDictionary<TKey, TValue>(object? source)
            where TKey : notnull
        {
            var result = new Dictionary<TKey, TValue>();

            if (source is not System.Collections.IDictionary dictionary)
            {
                return result;
            }

            foreach (System.Collections.DictionaryEntry entry in dictionary)
            {
                var mark = _objectsInCall;
                var key = entry.Key.MapTo<TKey>();
                if (key is not null) result[key] = entry.Value is null ? default! : MapToHere<TValue>(entry.Value)!;
                ChargeUnbuilt(mark);
            }

            return result;
        }

        private static PropertyInfo? FindSourceProperty(PropertyInfo[] sourceProps, string primaryName, string fallbackName)
        {
            // OPTIMIZATION: Use for loop instead of LINQ - avoids allocations
            PropertyInfo? fallbackMatch = null;
            for (int i = 0; i < sourceProps.Length; i++)
            {
                var prop = sourceProps[i];
                // Readability check removed - sourceProps is already filtered to readable
                if (prop.Name.Equals(primaryName, StringComparison.OrdinalIgnoreCase))
                {
                    return prop;
                }
                if (fallbackMatch == null && prop.Name.Equals(fallbackName, StringComparison.OrdinalIgnoreCase))
                {
                    fallbackMatch = prop;
                }
            }
            return fallbackMatch;
        }

        /// <summary>
        /// Builds the member initialisation for one pair, or null when the destination cannot be
        /// constructed without arguments.
        /// </summary>
        /// <remarks>
        /// Returned as an expression rather than a delegate so it can be used two ways: compiled on
        /// its own, which is what mapping a single object does, and inlined into a loop, which is
        /// what mapping a list does. Those two used to be the same code only by coincidence. The
        /// collection loop calling a delegate per element cost about 20 percent, and the alternative
        /// to this method was a second copy of the binding logic reachable only from the loop, which
        /// is the mistake CONTRIBUTING describes: three copies of the conversion cascade drifted and
        /// 1.2.3 shipped a mapper that dropped nested objects only when built by MapperFactory.
        /// </remarks>
        /// <summary>
        /// Assignments involving a public field on either side, which the property paths never see.
        /// </summary>
        /// <remarks>
        /// The resolution machinery is built on <c>PropertyInfo</c> throughout, so a field was
        /// invisible: a type exposing public fields mapped to nothing at all, with no diagnostic.
        /// AutoMapper and Mapperly both map them, and a caller mapping a struct or an interop type
        /// hits this immediately.
        ///
        /// Done as a separate pass rather than by widening every cache and signature to a member
        /// abstraction. That change would touch the conversion cascade, member resolution and all
        /// four delegate builders at once, for a case that is a minority of real DTOs. This pass
        /// only claims pairs the property paths did not, so it cannot disturb what already worked.
        /// </remarks>
        private static List<(MemberInfo Dest, MemberInfo Source)> FindFieldMembers(Type sourceType, Type destType)
        {
            const BindingFlags Public = BindingFlags.Public | BindingFlags.Instance;

            var sourceMembers = sourceType.GetFields(Public).Cast<MemberInfo>()
                .Concat(sourceType.GetProperties(Public).Where(p => p.GetGetMethod() != null && p.GetIndexParameters().Length == 0))
                .ToList();

            var found = new List<(MemberInfo, MemberInfo)>();

            foreach (var destField in destType.GetFields(Public).Where(f => !f.IsInitOnly && !f.IsLiteral))
            {
                var match = sourceMembers.FirstOrDefault(
                    m => string.Equals(m.Name, destField.Name, StringComparison.OrdinalIgnoreCase));

                if (match != null && TypeOf(match) == destField.FieldType) found.Add((destField, match));
            }

            // A destination property whose only source is a field. The property paths matched on
            // source properties alone, so these were dropped. Resolved through MemberResolution so
            // [IgnoreMap] and [MapFrom] mean the same here as there: this pass once copied a source
            // field onto an [IgnoreMap] property, so IsAdmin arrived true from a request body.
            var readable = GetCachedReadableProperties(sourceType);
            foreach (var destProp in destType.GetProperties(Public).Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
            {
                if (!MemberResolution.TryResolveSource(destProp, readable, out var resolved) || resolved != null) continue;

                var field = sourceType.GetFields(Public).FirstOrDefault(
                    f => string.Equals(f.Name, destProp.Name, StringComparison.OrdinalIgnoreCase));

                if (field != null && field.FieldType == destProp.PropertyType) found.Add((destProp, field));
            }

            return found;
        }

        private static Type TypeOf(MemberInfo member) =>
            member is PropertyInfo p ? p.PropertyType : ((FieldInfo)member).FieldType;

        /// <summary>
        /// Destination collections with no setter, which a member initialiser cannot bind.
        /// </summary>
        private static List<(PropertyInfo Dest, PropertyInfo Source, Type SourceItem, Type DestItem)> FindFillableCollections(
            Type sourceType, Type destType)
        {
            var found = new List<(PropertyInfo, PropertyInfo, Type, Type)>();
            var readable = GetCachedReadableProperties(sourceType);

            foreach (var destProp in destType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (destProp.CanWrite || destProp.GetIndexParameters().Length > 0) continue;

                // Without this an [IgnoreMap] collection was filled anyway, so an ignored Roles list
                // arrived holding whatever the source sent.
                if (destProp.GetCustomAttribute<IgnoreMapAttribute>() != null) continue;

                var destItem = ElementTypeOf(destProp.PropertyType);
                if (destItem is null) continue;
                if (!typeof(System.Collections.ICollection).IsAssignableFrom(destProp.PropertyType)
                    && !destProp.PropertyType.IsGenericType) continue;

                foreach (var sourceProp in readable)
                {
                    if (!string.Equals(sourceProp.Name, destProp.Name, StringComparison.OrdinalIgnoreCase)) continue;

                    var sourceItem = ElementTypeOf(sourceProp.PropertyType);
                    if (sourceItem is null) continue;

                    found.Add((destProp, sourceProp, sourceItem, destItem));
                    break;
                }
            }

            return found;
        }

        private static Type? ElementTypeOf(Type type)
        {
            if (type == typeof(string)) return null;
            if (type.IsArray) return type.GetElementType();

            foreach (var i in type.GetInterfaces().Concat(new[] { type }))
            {
                if (i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                {
                    return i.GetGenericArguments()[0];
                }
            }

            return null;
        }

        /// <summary>
        /// Wraps a member initialiser so setterless collections are filled after construction.
        /// </summary>
        /// <remarks>
        /// A member initialiser can only bind members it can assign, so a collection with no setter
        /// was skipped entirely and came back empty. Filling it needs statements after the object
        /// exists, which is a block rather than an initialiser, so the initialiser is assigned to a
        /// variable and the copies follow it.
        /// </remarks>
        internal static Expression WithFilledCollections(
            Expression memberInit, Type sourceType, Type destType, Expression typedSource, ElementFill fill)
        {
            var fillable = FindFillableCollections(sourceType, destType);
            var fieldMembers = FindFieldMembers(sourceType, destType);
            if (fillable.Count == 0 && fieldMembers.Count == 0) return memberInit;

            var result = Expression.Variable(destType, "result");
            var body = new List<Expression> { Expression.Assign(result, memberInit) };

            foreach (var (dest, source) in fieldMembers)
            {
                body.Add(Expression.Assign(
                    Expression.MakeMemberAccess(result, dest),
                    Expression.MakeMemberAccess(typedSource, source)));
            }

            foreach (var (destProp, sourceProp, sourceItem, destItem) in fillable)
            {
                var copy = typeof(PropertyConversion)
                    .GetMethod(nameof(PropertyConversion.CopyInto), BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public)!
                    .MakeGenericMethod(sourceItem, destItem);

                // TypeAs, not Convert. The eligibility test can only see the declared type, and a
                // getter-only member declared as IEnumerable<T> can return anything at run time: an
                // iterator from a computed getter is not an ICollection<T>, and the hard cast threw
                // InvalidCastException from inside the compiled delegate. Section 6 of CLAUDE.md is
                // explicit that a value of the wrong shape is dropped rather than thrown, and
                // CopyInto already treats a null destination as nothing to do.
                body.Add(Expression.Call(
                    copy,
                    Expression.Property(typedSource, sourceProp),
                    Expression.TypeAs(Expression.Property(result, destProp), typeof(ICollection<>).MakeGenericType(destItem)),
                    Expression.Constant(fill, typeof(ElementFill))));
            }

            body.Add(result);
            return Expression.Block(new[] { result }, body);
        }

        private static MemberInitExpression? TryBuildMemberInit(
            Type sourceType, Type destType, Expression typedSource, Expression sourceAsObject, bool isSourceVisible)
        {
            if (destType.GetConstructor(Type.EmptyTypes) is null && !destType.IsValueType) return null;

            var sourceProps = GetCachedReadableProperties(sourceType);
            var destProps = GetCachedWritableProperties(destType);
            var bindings = new List<MemberBinding>(destProps.Length);

            for (int i = 0; i < destProps.Length; i++)
            {
                var binding = TryBindMember(destProps[i], sourceProps, typedSource, sourceAsObject, isSourceVisible, out _);
                if (binding != null) bindings.Add(binding);
            }

            return Expression.MemberInit(Expression.New(destType), bindings);
        }

        /// <summary>
        /// The constructing map's decision for one writable destination member, with the source path
        /// it reads: one property for a direct match, several for a flattened one.
        /// </summary>
        private static MemberBinding? TryBindMember(
            PropertyInfo destProp, PropertyInfo[] sourceProps, Expression typedSource, Expression sourceAsObject,
            bool isSourceVisible, out List<PropertyInfo>? sourcePath)
        {
            sourcePath = null;
            if (!MemberResolution.TryResolveSource(destProp, sourceProps, out var sourceProp)) return null;

            if (sourceProp != null)
            {
                var binding = CreatePropertyBinding(destProp, sourceProp, typedSource, sourceAsObject, isSourceVisible);
                if (binding != null) sourcePath = new List<PropertyInfo> { sourceProp };
                return binding;
            }

            return TryBindFlattenedPath(destProp, sourceProps, typedSource, out sourcePath);
        }

        /// <summary>
        /// The destination members the mapper fills for this pair, each with the source path it
        /// reads, keyed case-insensitively by member name.
        /// </summary>
        /// <remarks>
        /// For callers that report on a mapping rather than perform one: the validators and the
        /// audit. They each kept their own matching rules, matching by name or by prefix, and so
        /// reported a flattened <c>CustomerName</c> as unmapped when it was filled and a
        /// <c>long</c> into an <c>int</c> as mapped when it was dropped. This asks the same
        /// per-member decision the compiled map makes, so the two cannot disagree.
        /// </remarks>
        internal static Dictionary<string, IReadOnlyList<MemberInfo>> GetBoundMembers(Type sourceType, Type destType)
        {
            var bound = new Dictionary<string, IReadOnlyList<MemberInfo>>(StringComparer.OrdinalIgnoreCase);
            var sourceProps = GetCachedReadableProperties(sourceType);
            var typedSource = Expression.Parameter(sourceType, "source");
            var sourceAsObject = Expression.Convert(typedSource, typeof(object));

            foreach (var destProp in GetCachedWritableProperties(destType))
            {
                if (TryBindMember(destProp, sourceProps, typedSource, sourceAsObject, true, out var path) != null)
                {
                    bound[destProp.Name] = path!;
                }
            }

            foreach (var (destProp, sourceProp, _, _) in FindFillableCollections(sourceType, destType))
            {
                bound[destProp.Name] = new MemberInfo[] { sourceProp };
            }

            // A property filled from a public source field is bound by a separate pass, so leaving it
            // out here reported a member unmapped that the mapper fills.
            foreach (var (dest, source) in FindFieldMembers(sourceType, destType))
            {
                if (dest is PropertyInfo && !bound.ContainsKey(dest.Name)) bound[dest.Name] = new[] { source };
            }

            return bound;
        }

        private static MemberBinding? CreatePropertyBinding(PropertyInfo destProp, PropertyInfo sourceProp,
            Expression typedSource, Expression sourceAsObject, bool isSourceVisible)
        {
            Expression propExp;
            if (isSourceVisible && sourceProp.GetGetMethod()?.IsPublic == true)
            {
                propExp = Expression.Property(typedSource, sourceProp);
            }
            else
            {
                var getValue = typeof(PropertyInfo).GetMethod("GetValue", new[] { typeof(object), typeof(object[]) })!;
                var call = Expression.Call(Expression.Constant(sourceProp), getValue, sourceAsObject, Expression.Constant(null, typeof(object[])));
                propExp = Expression.Convert(call, sourceProp.PropertyType);
            }

            var value = PropertyConversion.TryBuild(
                propExp, sourceProp.PropertyType, destProp.PropertyType, BuildNestedMapCall);

            return value is null ? null : Expression.Bind(destProp, value);
        }

        /// <summary>
        /// The recursive <c>MapTo&lt;T&gt;(object)</c> call used for a nested complex object.
        /// </summary>
        /// <remarks>
        /// Selected by exact signature. This used to be
        /// <c>GetMethods().First(m =&gt; m.Name == "MapTo" &amp;&amp; ...)</c>, and three public overloads
        /// satisfy that predicate: the <c>object</c> one, the <c>IEnumerable</c> one and the
        /// <c>IDictionary</c> one. <see cref="Type.GetMethods()"/> does not guarantee order, so
        /// which overload got picked was not decided by the code. It happened to be the right one
        /// on .NET 8; a different order would have produced either a delegate-build failure or, via
        /// the <c>IDictionary</c> overload's <c>where T : new()</c> constraint, an
        /// <see cref="ArgumentException"/> from <c>MakeGenericMethod</c> for any destination
        /// without a public parameterless constructor.
        /// </remarks>
        internal static Expression BuildNestedMapCall(Expression propExp, Type targetType)
        {
            // One holder per nested member per compiled parent, captured as a constant in the
            // expression tree. It outlives nothing the parent delegate does not.
            var holderType = typeof(NestedMemberMapper<>).MakeGenericType(targetType);
            var holder = Activator.CreateInstance(holderType)!;

            return Expression.Call(
                Expression.Constant(holder, holderType),
                holderType.GetMethod(nameof(NestedMemberMapper<object>.Map))!,
                Expression.Convert(propExp, typeof(object)));
        }

        /// <summary>
        /// Maps one nested member of one compiled parent, remembering what it resolved last time.
        /// </summary>
        /// <remarks>
        /// The nested call used to go back through the public <c>MapTo&lt;T&gt;(object)</c> entry
        /// point, which is correct and was measurably the most expensive thing in a map. Per nested
        /// member per item it paid a <c>GetType</c>, a tuple key construction, a dictionary lookup
        /// for the delegate and a second one inside <c>NeedsDepthTracking</c>. Measured on an idle
        /// machine at 100 items, one nested reference cost 65 ns per item against 39.6 ns for the
        /// whole of the rest of the mapping, and a second nested reference cost the same again.
        ///
        /// Resolution is per call site rather than global because the answer is almost always the
        /// same one: a given member of a given parent nearly always holds the same runtime type.
        /// The runtime type is still checked on every call, so a member declared as a base type and
        /// holding a derived one is handled exactly as before. It just stops paying for two hash
        /// lookups to learn what it already knew.
        ///
        /// The whole thing is skipped under <see cref="UseLruCache"/>. That mode exists to bound
        /// memory, and a per-call-site cache nothing evicts is the opposite of that.
        /// </remarks>
        internal sealed class NestedMemberMapper<TDest>
        {
            private sealed class Resolved
            {
                internal readonly Type SourceType;
                internal readonly Func<object, TDest> Map;
                internal readonly bool NeedsDepth;
                internal readonly bool ChecksInstances;
                internal readonly bool ReusesCopies;
                internal readonly bool SharesCollection;
                internal readonly int Generation;

                internal Resolved(Type sourceType, Func<object, TDest> map, bool needsDepth, int generation)
                {
                    SourceType = sourceType;
                    Map = map;
                    NeedsDepth = needsDepth;
                    ChecksInstances = needsDepth && CanReachItself(sourceType);
                    ReusesCopies = ChecksInstances && Reuses(sourceType, typeof(TDest));
                    SharesCollection = !needsDepth && IsCollection(sourceType) && Reuses(sourceType, typeof(TDest));
                    Generation = generation;
                }
            }

            // A single reference, written and read atomically, so a torn pair is not possible. Two
            // threads racing to resolve compute the same answer, so the loser overwriting the
            // winner costs nothing.
            private volatile Resolved? _resolved;

            [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
            public TDest? Map(object? source)
            {
                if (source is null) return default;

                var resolved = _resolved;
                var sourceType = source.GetType();

                if (resolved is null
                    || !ReferenceEquals(resolved.SourceType, sourceType)
                    || resolved.Generation != System.Threading.Volatile.Read(ref _cacheGeneration))
                {
                    return ResolveAndMap(source, sourceType);
                }

                // Its own method, so the frame of every level is the same as without the setting.
                if (_preserving) return Preserving(source, resolved);

                if (!resolved.NeedsDepth)
                {
                    return resolved.Map(source);
                }

                if (!IncrementDepth(source, typeof(TDest), resolved.ChecksInstances)) return default;
                try
                {
                    if (EndsStretch()) return RunStretch(resolved.Map, source);
                    return resolved.Map(source);
                }
                finally
                {
                    DecrementDepth(source, typeof(TDest), resolved.ChecksInstances);
                }
            }

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining | OptimizedFromTheFirstCall)]
            private static TDest? Preserving(object source, Resolved resolved)
            {
                if (!resolved.NeedsDepth)
                {
                    return resolved.SharesCollection ? MapShared(source, typeof(TDest), resolved.Map) : resolved.Map(source);
                }

                if (resolved.ReusesCopies && Reused(source, typeof(TDest)) is { } copy) return (TDest)copy;
                if (!IncrementDepth(source, typeof(TDest), resolved.ChecksInstances)) return default;
                try
                {
                    return Kept(source, typeof(TDest), EndsStretch() ? RunStretch(resolved.Map, source) : resolved.Map(source));
                }
                finally
                {
                    DecrementDepth(source, typeof(TDest), resolved.ChecksInstances);
                }
            }

            [System.Runtime.CompilerServices.MethodImpl(OptimizedFromTheFirstCall)]
            private TDest? ResolveAndMap(object source, Type sourceType)
            {
                // The public path compiles and caches the delegate, and tracks depth while doing
                // it, so the first call through a holder is exactly what it always was.
                var result = _callHeld ? MapToNested<TDest>(source) : source.MapTo<TDest>();

                if (!_useLruCache && _mapToCache.TryGetValue((sourceType, typeof(TDest)), out var cached))
                {
                    _resolved = new Resolved(
                        sourceType,
                        (Func<object, TDest>)cached,
                        NeedsDepthTracking(sourceType),
                        System.Threading.Volatile.Read(ref _cacheGeneration));
                }

                return result;
            }
        }

        /// <summary>
        /// Builds a null safe read along a flattened path, or null when the path does not resolve.
        /// </summary>
        /// <remarks>
        /// One implementation for all three delegate builders. There were three, differing only in
        /// how they reached the source, which is exactly the drift CONTRIBUTING describes: the typed
        /// door, the untyped door and the instance mapper each had their own flattening, so a fix
        /// applied to one left the other two behind.
        ///
        /// A null anywhere along the chain yields the destination default rather than throwing, so
        /// Customer.Address.City reads as null when Customer is null, when Address is null, and when
        /// neither is.
        /// </remarks>
        internal static MemberBinding? TryBindFlattenedPath(
            PropertyInfo destProp, PropertyInfo[] sourceProps, Expression source) =>
            TryBindFlattenedPath(destProp, sourceProps, source, out _);

        internal static MemberBinding? TryBindFlattenedPath(
            PropertyInfo destProp, PropertyInfo[] sourceProps, Expression source, out List<PropertyInfo>? path)
        {
            if (!PropertyConversion.TryFindFlattenedPath(
                    destProp, sourceProps, GetCachedReadableProperties, out path))
            {
                path = null;
                return null;
            }

            Expression access = source;
            Expression? guard = null;

            // Every step but the last can be null, and each one needs testing before the next is
            // read. Built inside out so the guards nest in the order they must be evaluated.
            for (var i = 0; i < path.Count; i++)
            {
                access = Expression.Property(access, path[i]);

                if (i == path.Count - 1) break;
                if (!access.Type.IsValueType || Nullable.GetUnderlyingType(access.Type) != null)
                {
                    var isNull = Expression.Equal(access, Expression.Constant(null, access.Type));
                    guard = guard is null ? isNull : Expression.OrElse(guard, isNull);
                }
            }

            Expression value;
            try
            {
                value = access.Type == destProp.PropertyType
                    ? access
                    : Expression.Convert(access, destProp.PropertyType);
            }
            catch (InvalidOperationException)
            {
                // The names lined up and the types do not. Leaving the member unmapped is what the
                // engine does everywhere else for a pair it cannot convert.
                path = null;
                return null;
            }

            if (guard != null)
            {
                value = Expression.Condition(guard, Expression.Default(destProp.PropertyType), value);
            }

            return Expression.Bind(destProp, value);
        }

        /// <summary>
        /// Attempts to create a binding for flattened properties (e.g., AddressCity -> Address.City).
        /// </summary>
        private static MemberBinding? TryCreateFlattenedBinding(PropertyInfo destProp, PropertyInfo[] sourceProps,
            Expression typedSource, Expression sourceAsObject, bool isSourceVisible)
        {
            // Try to find nested properties by splitting the destination name
            // OPTIMIZATION: Use for loop instead of foreach
            for (int i = 0; i < sourceProps.Length; i++)
            {
                var sourceProp = sourceProps[i];

                // OPTIMIZATION: Use cached readable properties for nested type
                var nestedProps = GetCachedReadableProperties(sourceProp.PropertyType);

                if (PropertyConversion.TryFindFlattenedSource(destProp, sourceProp, nestedProps, out var nestedProp)
                    && nestedProp != null)
                {
                    // Build: source.Address?.City ?? default
                    var parentAccess = Expression.Property(typedSource, sourceProp);
                    var nestedAccess = Expression.Property(parentAccess, nestedProp);

                    // Handle null parent with conditional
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

    /// <summary>
    /// The mapper stopped the call rather than return part of the graph. Its own type so that no
    /// fallback that turns a failure into a default can catch it.
    /// </summary>
    internal abstract class CallStoppedException : InvalidOperationException
    {
        private protected CallStoppedException(string message) : base(message) { }
    }

    /// <summary>The call reached <see cref="Mapper.MaxObjectsPerCall"/>.</summary>
    internal sealed class MaxObjectsPerCallException : CallStoppedException
    {
        internal MaxObjectsPerCallException(string message) : base(message) { }
    }

    /// <summary>The graph goes deeper than what is left of the thread's stack can hold.</summary>
    internal sealed class GraphTooDeepException : CallStoppedException
    {
        internal GraphTooDeepException(int depth) : base(Explain(
            depth > 0 ? $"{depth:N0} levels down" : "by maps started from a converter or a constructor factory",
            "or put [IgnoreMap] on the member that nests"))
        { }

        /// <summary>The message, shared with Mapsicle.Compat, whose exception has AutoMapper's base class.</summary>
        internal static string Explain(string where, string lastRemedy) =>
            $"[Mapsicle] The graph is too deep for this thread's stack, which was nearly used up {where} " +
            "with more to map. The call stopped and nothing was returned, rather than a graph cut short; " +
            "a destination passed in may be partly filled. Run the map on a thread with a larger stack, " +
            $"new Thread(work, maxStackSize), or map the graph in parts, {lastRemedy}. If the graph is not deep, " +
            "look for a converter or resolver that asks for the map it is part of, which never ends.";
    }
}
