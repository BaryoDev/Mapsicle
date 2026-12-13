using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.ExceptionServices;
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

        private int _maxObjectsPerCall = Mapper.DefaultMaxObjectsPerCall;

        /// <summary>
        /// The most objects of types that can reach their own type that one call maps before it
        /// throws. Default: 1,000,000. Zero or a negative value does not turn the limit off: it
        /// is refused and the default is kept. For no practical limit, set <see cref="int.MaxValue"/>.
        /// </summary>
        /// <remarks>See <see cref="Mapper.MaxObjectsPerCall"/>.</remarks>
        public int MaxObjectsPerCall
        {
            get => _maxObjectsPerCall;
            set => _maxObjectsPerCall = value > 0 ? value : Mapper.DefaultMaxObjectsPerCall;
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
        private readonly AsyncLocal<PathFrame?> _path = new();
        private bool _disposed;

        // PropertyInfo cache for this instance
        private readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

        public MapperInstance(MapperOptions options)
        {
            _options = options;
            _mapToCache = new LruCache<(Type, Type), Delegate>(options.MaxCacheSize);
            _mapCache = new LruCache<(Type, Type), Action<object, object>>(options.MaxCacheSize);
        }

        // ---- The path the cycle and depth checks read ---------------------------------------------
        //
        // What holds, whatever the thread cache below contains:
        //  1. The path is _path.Value, an immutable chain of PathFrame, one frame for each map open
        //     on this logical branch, innermost first. It is the only record of the path.
        //  2. Each map that enters MapTo<T>(object), and each item of MapTo<T>(IEnumerable) whose
        //     type can reach its own type, pushes one frame and puts the parent back when it ends,
        //     thrown or not. Not levels: the list itself, an item whose type cannot reach itself, a
        //     value or string destination, and the root of Map(source, destination).
        //  3. The next map's depth is the innermost frame's Depth + 1, or 0 with no frame.
        //  4. A map is refused as a repeat when a Checked frame on the chain holds the same
        //     instance and destination type. A frame is Checked when its type can reach itself, or
        //     when it opened at MaxDepth or deeper.
        //  5. A task, a Parallel body, a thread, or a callback run under a captured
        //     ExecutionContext sees the chain as it was when its context was captured, and nothing
        //     its parent or its siblings push afterwards. A list item has a frame, so this holds
        //     inside list items too.
        //  6. Each factory has its own _path. Another factory's maps are not on this one's path,
        //     and a call through another factory neither resets this one's depth nor adds to it.
        //
        // The thread cache answers rule 4 faster and decides nothing: a hash set of the Checked
        // frames of the one chain it was built from, used only when that chain is the one being
        // asked about. It holds no factory, is emptied when the last map on the thread ends, and
        // can be dropped at any time. UsesPathCache = false drops it, and the cycle door tests run
        // both ways.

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

            var frame = Enter(source, destType);
            if (frame is null) return default;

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
                Leave(frame);
            }
        }

        /// <summary>Puts the map on the path, or refuses it with null.</summary>
        /// <remarks>
        /// Kept out of <see cref="MapTo{T}(object)"/>, which runs once per level of a deep graph: its
        /// locals there made each level take more stack, and a chain the stack guard let through
        /// whole was cut short.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private PathFrame? Enter(object source, Type destination)
        {
            var parent = _path.Value;
            var depth = parent is null ? 0 : parent.Depth + 1;
            var sourceType = source.GetType();
            Mapper.TracksDepth(sourceType, out var checksInstances);
            var refusal = Refusal(parent, source, destination, depth, checksInstances);
            if (refusal != null)
            {
                // Refused, nothing opens and nothing closes. On a thread with no map open, such as
                // a pool thread a callback ran on, the cache the lookup filled would keep the
                // inherited path's objects alive.
                DropIfIdle();
                _options.Logger?.Invoke(refusal);
                return null;
            }

            // Every outermost map is a call, whatever it maps, and its frame holds the call's count.
            // Every frame under it, on any thread or task, reaches that frame.
            var isChecked = checksInstances || depth >= _options.MaxDepth;
            var call = BudgetOf(parent);
            PathFrame frame;
            if (call is null)
            {
                var root = new CallFrame(source, destination, parent, depth, isChecked);
                if (checksInstances) Charge(root);
                frame = root;
            }
            else
            {
                if (checksInstances) Charge(call);
                frame = new BudgetedFrame(source, destination, parent, depth, isChecked, call);
            }

            Opened(frame);
            _path.Value = frame;
            return frame;
        }

        /// <summary>
        /// The call a frame is under. A list item's frame is a plain one, the size it always was,
        /// whose parent is the list's frame, so the call is found on the frame or the one above it.
        /// </summary>
        private static CallFrame? BudgetOf(PathFrame? frame) =>
            frame as CallFrame ?? (frame as BudgetedFrame)?.Call
            ?? frame?.Parent as CallFrame ?? (frame?.Parent as BudgetedFrame)?.Call;

        /// <summary>
        /// Counts one more object for the call, or records the limit on the call and throws it
        /// before the object is built. Recorded first, so the call throws it on the way out even
        /// when something between here and there swallowed it, a task's caller included.
        /// </summary>
        private void Charge(CallFrame call)
        {
            var limit = _options.MaxObjectsPerCall;
            if (Interlocked.Increment(ref call.Objects) <= limit) return;

            Trip(call, limit);
        }

        // Its own method: a lambda capturing the limit in Charge cost a closure on every count.
        private static void Trip(CallFrame call, int limit)
        {
            MaxObjectsPerCallException hit;
            lock (_hits)
            {
                if (!_hits.TryGetValue(call, out hit!))
                {
                    hit = Mapper.TooManyObjects(limit);
                    _hits.Add(call, hit);
                }
            }

            DropIfIdle();
            ExceptionDispatchInfo.Capture(hit).Throw();
        }

        // The limit each call that reached it threw, kept off the frame so that every call's
        // frame stays one int larger than a plain one and no more. Only a call over the limit
        // has an entry, and it goes with the frame.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CallFrame, MaxObjectsPerCallException> _hits = new();

        private static MaxObjectsPerCallException? HitOf(CallFrame call) =>
            _hits.TryGetValue(call, out var hit) ? hit : null;

        /// <summary>
        /// For a catch that could turn a failure into a default: rethrows the limit if the call
        /// reached it, or if the caught exception carries it.
        /// </summary>
        private void ThrowIfLimitHit(Exception caught)
        {
            if (BudgetOf(_path.Value) is { } call && HitOf(call) is { } hit) ExceptionDispatchInfo.Capture(hit).Throw();
            Mapper.ThrowIfLimitHit(caught);
        }

        /// <summary>Throws the limit if the call reached it, once the call is over.</summary>
        private void ThrowIfHit(PathFrame frame)
        {
            if (frame is CallFrame call && Volatile.Read(ref call.Objects) > _options.MaxObjectsPerCall && HitOf(call) is { } hit)
            {
                ExceptionDispatchInfo.Capture(hit).Throw();
            }
        }

        /// <summary>
        /// For a call whose parts each start at the top, a list's items or an existing
        /// destination's members: one frame that is not a level and carries one count for them all.
        /// </summary>
        /// <returns>The frame, or null when the path already carries a count.</returns>
        private PathFrame? OpenCall(object source, Type destination, PathFrame? context, bool onPath = true)
        {
            if (BudgetOf(context) != null) return null;

            var call = new CallFrame(source, destination, context, context is null ? -1 : context.Depth, false);
            Opened(call);
            if (onPath) _path.Value = call;
            return call;
        }

        private void CloseCall(PathFrame call)
        {
            if (ReferenceEquals(_path.Value, call)) _path.Value = call.Parent;
            Closed(call);
            ThrowIfHit(call);
        }

        private void Leave(PathFrame frame)
        {
            _path.Value = frame.Parent;
            Closed(frame);
            ThrowIfHit(frame);
        }

        /// <summary>One map on this mapper's path. Never changed once made.</summary>
        private class PathFrame
        {
            internal readonly object Source;
            internal readonly Type Destination;
            internal readonly PathFrame? Parent;
            internal readonly int Depth;
            internal readonly bool Checked;

            internal PathFrame(object source, Type destination, PathFrame? parent, int depth, bool isChecked)
            {
                Source = source;
                Destination = destination;
                Parent = parent;
                Depth = depth;
                Checked = isChecked;
            }
        }

        /// <summary>A frame inside a call, holding the call's frame.</summary>
        private sealed class BudgetedFrame : PathFrame
        {
            internal readonly CallFrame Call;

            internal BudgetedFrame(object source, Type destination, PathFrame? parent, int depth, bool isChecked, CallFrame call)
                : base(source, destination, parent, depth, isChecked)
            {
                Call = call;
            }
        }

        /// <summary>
        /// The outermost frame of a call: a map with no call above it, a list, or a map onto an
        /// existing destination. Holds the objects of types that can reach their own type the call
        /// has mapped; past the limit, the exception it threw is in <see cref="_hits"/>.
        /// </summary>
        private sealed class CallFrame : PathFrame
        {
            internal int Objects;

            internal CallFrame(object source, Type destination, PathFrame? parent, int depth, bool isChecked)
                : base(source, destination, parent, depth, isChecked)
            {
            }
        }

        /// <summary>The Checked frames of one chain, for a lookup by hash instead of a walk.</summary>
        private sealed class PathCache
        {
            // The chain the set describes. Compared by reference: a frame never changes, so the
            // same frame means the same chain.
            internal PathFrame? Frame;

            // Maps open on this thread, any mapper. At zero the set is emptied, so a pool thread
            // does not keep a finished map's objects alive.
            internal int OpenMaps;

            internal readonly HashSet<(object, Type)> Checked = new(PathKeyIdentity.Instance);
        }

        [ThreadStatic]
        private static PathCache? _cache;

        [ThreadStatic]
        private static long _lookups;

        [ThreadStatic]
        private static long _visits;

        /// <summary>Off, each lookup walks the chain. Results do not change; for tests.</summary>
        internal bool UsesPathCache { get; set; } = true;

        /// <summary>How many path lookups this thread has made, through any mapper. For tests.</summary>
        internal static long PathLookupsOnThisThread => _lookups;

        /// <summary>How many frames this thread's lookups have walked, through any mapper. For tests.</summary>
        internal static long PathFramesWalkedOnThisThread => _visits;

        private void Opened(PathFrame frame)
        {
            if (!UsesPathCache) return;

            var cache = _cache ??= new PathCache();
            cache.OpenMaps++;
            if (!ReferenceEquals(cache.Frame, frame.Parent)) return;

            if (frame.Checked && !cache.Checked.Add((frame.Source, frame.Destination)))
            {
                // Rule 4 refused a repeat before a frame was made, so this cannot happen. If it
                // does, the set no longer matches a chain: drop it.
                Drop(cache);
                return;
            }

            cache.Frame = frame;
        }

        private void Closed(PathFrame frame)
        {
            if (!UsesPathCache) return;

            var cache = _cache;
            if (cache is null) return;

            if (ReferenceEquals(cache.Frame, frame))
            {
                if (frame.Checked) cache.Checked.Remove((frame.Source, frame.Destination));
                cache.Frame = frame.Parent;
            }

            if (--cache.OpenMaps <= 0)
            {
                cache.OpenMaps = 0;
                if (cache.Frame != null) Drop(cache);
            }
        }

        private static void DropIfIdle()
        {
            if (_cache is { OpenMaps: 0, Frame: not null } cache) Drop(cache);
        }

        private static void Drop(PathCache cache)
        {
            cache.Frame = null;
            cache.Checked.Clear();
        }

        private bool IsOnPath(PathFrame? parent, object source, Type destination)
        {
            if (!UsesPathCache)
            {
                for (var at = parent; at != null; at = at.Parent)
                {
                    _visits++;
                    if (at.Checked && ReferenceEquals(at.Source, source) && at.Destination == destination) return true;
                }

                return false;
            }

            var cache = _cache ??= new PathCache();
            if (!ReferenceEquals(cache.Frame, parent))
            {
                cache.Checked.Clear();
                for (var at = parent; at != null; at = at.Parent)
                {
                    _visits++;
                    if (at.Checked) cache.Checked.Add((at.Source, at.Destination));
                }

                cache.Frame = parent;
            }

            return cache.Checked.Contains((source, destination));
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
        /// <param name="parent">The innermost open map, null at the root.</param>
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
        /// <returns>Null to enter, or what to log for a refusal.</returns>
        private string? Refusal(PathFrame? parent, object source, Type destination, int depth, bool checksInstances)
        {
            if (depth < _options.MaxDepth)
            {
                if (!checksInstances) return null;
            }
            else if (depth >= Mapper.StackGuardDepth)
            {
                return $"[Mapsicle] Depth {Mapper.StackGuardDepth} reached, stopping to protect the stack";
            }
            else if (!Mapper.HasStackHeadroom())
            {
                return $"[Mapsicle] Stack nearly exhausted at depth {depth}, stopping to protect the process";
            }

            _lookups++;
            return IsOnPath(parent, source, destination)
                ? "[Mapsicle] Circular reference reached, the same instance is already being mapped"
                : null;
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
            var context = _path.Value;

            // One count for every item, carried by a frame for the list. Items checked one at a
            // time hang their frames under it without it being put on the path, so the context
            // put back after each item stays what it was and costs nothing to restore. Any other
            // item that can lead to counted objects maps with it on the path.
            PathFrame? call = null;
            var list = context;

            // The frame of the item being mapped. The list's own context is put back as soon as
            // the item's map returns or throws, so the enumerator's MoveNext and Dispose run on
            // the list's path, not the item's.
            var holds = UsesPathCache;
            if (holds) (_cache ??= new PathCache()).OpenMaps++;

            try
            {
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
                        if (call is null && (call = OpenCall(source, typeof(List<T>), context, onPath: false)) != null) list = call;
                        if (ReferenceEquals(list, context))
                        {
                            result.Add(MapTo<T>(item)!);
                            continue;
                        }

                        _path.Value = list;
                        try
                        {
                            result.Add(MapTo<T>(item)!);
                        }
                        finally
                        {
                            _path.Value = context;
                        }

                        continue;
                    }

                    // Lazily get mapper for first non-null item type
                    if (itemMapper is null)
                    {
                        itemType = item.GetType();
                        var key = (itemType, typeof(T));
                        itemMapper = (Func<object, T>)_mapToCache.GetOrAdd(key, k => BuildMapToDelegate<T>(k.Item1, k.Item2));
                        perItem = Mapper.CanReachItself(itemType);
                        if ((call = OpenCall(source, typeof(List<T>), context, onPath: !perItem)) != null)
                        {
                            list = call;
                            if (!perItem) context = call;
                        }
                    }

                    if (!perItem)
                    {
                        result.Add(itemMapper(item)!);
                        continue;
                    }

                    var depth = list is null ? 0 : list.Depth + 1;
                    var refusal = Refusal(list, item, typeof(T), depth, true);
                    if (refusal != null)
                    {
                        _options.Logger?.Invoke(refusal);
                        result.Add(default!);
                        continue;
                    }

                    // Plain under the list's own frame, which carries the count. Under any other
                    // frame, such as an item of an outer list, the item's frame carries it itself.
                    var budget = BudgetOf(list)!;
                    Charge(budget);
                    var open = list is CallFrame || list is BudgetedFrame
                        ? new PathFrame(item, typeof(T), list, depth, true)
                        : new BudgetedFrame(item, typeof(T), list, depth, true, budget);
                    Opened(open);
                    _path.Value = open;
                    try
                    {
                        result.Add(itemMapper(item)!);
                    }
                    finally
                    {
                        _path.Value = context;
                        Closed(open);
                    }
                }
            }
            finally
            {
                if (call != null) CloseCall(call);
                if (holds && _cache is { } cache && --cache.OpenMaps <= 0)
                {
                    cache.OpenMaps = 0;
                    if (cache.Frame != null) Drop(cache);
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

            // The destination is not a level, so each member starts at the top: one count for all.
            var call = OpenCall(source, typeof(TDest), _path.Value);
            try
            {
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
            finally
            {
                if (call != null) CloseCall(call);
            }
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
            var fromEnumerable = Mapper.FindCollectionConstructor(destType, targetItemType);

            if (fromEnumerable != null)
            {
                var exception = Expression.Parameter(typeof(Exception), "ex");
                var built = Expression.Convert(Expression.New(fromEnumerable, call), destType);

                var guarded = Expression.TryCatch(
                    built,
                    Expression.Catch(
                        exception,
                        Expression.Block(
                            Expression.Call(
                                Expression.Constant(this),
                                typeof(MapperInstance).GetMethod(nameof(ThrowIfLimitHit), BindingFlags.NonPublic | BindingFlags.Instance)!,
                                exception),
                            Expression.Call(
                                Expression.Constant(this),
                                typeof(MapperInstance)
                                    .GetMethod(nameof(LogCollectionFallback), BindingFlags.NonPublic | BindingFlags.Instance)!
                                    .MakeGenericMethod(destType),
                                exception))));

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
