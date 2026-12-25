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
        /// The most units of work one call does before it throws: each object built, and each element
        /// of a collection with no object built for it. Default: 1,000,000. Zero or a
        /// negative value does not turn the limit off: it is refused and the default is kept. For
        /// no practical limit, set <see cref="int.MaxValue"/>.
        /// </summary>
        /// <remarks>See <see cref="Mapper.MaxObjectsPerCall"/>.</remarks>
        public int MaxObjectsPerCall
        {
            get => _maxObjectsPerCall;
            set => _maxObjectsPerCall = value > 0 ? value : Mapper.DefaultMaxObjectsPerCall;
        }

        /// <summary>
        /// Off by default. On, one call builds one destination object per source instance and
        /// destination type for a type that can reach its own type, and a reference back to an
        /// instance still being mapped holds that object instead of null. Read when the mapper is
        /// created.
        /// </summary>
        /// <remarks>See <see cref="Mapper.PreserveReferences"/>.</remarks>
        public bool PreserveReferences { get; set; }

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

        // Fills a collection with no setter under this mapper's call and with its settings.
        private ElementFill? _fill;

        // MapperOptions.PreserveReferences, read once, so no call can see it change.
        private readonly bool _preserve;

        // PropertyInfo cache for this instance
        private readonly ConcurrentDictionary<Type, PropertyInfo[]> _propertyCache = new();

        public MapperInstance(MapperOptions options)
        {
            _options = options;
            _preserve = options.PreserveReferences;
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

            // Fast path for scalars, which build nothing and need no call. A struct can hold
            // collections and objects, so it goes through the call like a class.
            if (Mapper.IsScalar(destType))
            {
                if (_mapToCache.TryGetValue(key, out var cachedMapper))
                {
                    return ((Func<object, T>)cachedMapper)(source);
                }
            }

            if (_preserve) return MapPreserving<T>(source);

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

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private T? MapPreserving<T>(object source)
        {
            var parent = _path.Value;
            return MapObject<T>(source, parent, parent);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private PathFrame? Enter(object source, Type destination) => Enter(source, destination, _path.Value);

        private void Leave(PathFrame frame)
        {
            _path.Value = frame.Parent;
            Closed(frame);
            ThrowIfHit(frame);
        }

        /// <summary>
        /// Maps one object under <paramref name="parent"/> with PreserveReferences on, and puts
        /// <paramref name="restore"/> back on the path when it is done.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private T? MapObject<T>(object source, PathFrame? parent, PathFrame? restore)
        {
            var destType = typeof(T);
            var copy = TryReuse(source, destType, parent);
            if (copy is not null && copy != Claimed) return (T)copy;

            var frame = Enter(source, destType, parent, claimed: copy is not null);
            if (frame is null) return default;

            T? mapped;
            try
            {
                // Use THIS instance's cache, not static Mapper. Asked first, because the factory
                // lambda captures this mapper and so is a new delegate on every call.
                var key = (source.GetType(), destType);
                if (!_mapToCache.TryGetValue(key, out var cached))
                {
                    cached = _mapToCache.GetOrAdd(key, k => BuildMapToDelegate<T>(k.Item1, k.Item2));
                }

                mapped = Keep(frame, source, destType, ((Func<object, T>)cached)(source));
            }
            catch (Exception) when (Abandon(frame, source, destType))
            {
                throw;
            }
            finally
            {
                Leave(frame, restore);
            }

            return mapped;
        }

        // ---- One destination object per instance in a call -----------------------------------------
        //
        // For a type that can reach its own type, each source instance has one destination object
        // per destination type in a call. It is registered as soon as it is constructed, before its
        // members are filled, so a reference back to an instance still being mapped gets the
        // object being filled, and every later reference in the call gets the same object, on any
        // task or Parallel branch under the call.
        //
        // Kept in a table beside the call's frame rather than on it, so a call that maps nothing of
        // the kind allocates nothing more, and taken off when the call's frame closes, thrown or not.
        //
        // Two branches that reach the same instance at once: the first claims it, and the other
        // waits only until the first has constructed its object, which happens before any member
        // is mapped, so the wait cannot hold on a map of its own. It then shares that object, which
        // may still be being filled; the graph is complete when the call returns, as any graph with
        // a cycle is. One copy per instance either way. An object built through a constructor with
        // arguments maps those arguments before it exists, so it is not claimed: two branches may
        // build one each, and the first registered is the one every later reference gets.
        //
        // A reference to an instance still building its constructor arguments stays null, and a map
        // that throws leaves its object half-filled. Either way a copy registered since that map
        // started may lead to the null or the half-filled object, so the ticks from its start to
        // now are void: a copy stamped inside them is never handed out again, and the instance is
        // mapped again if it is reached. Voiding is one entry, merged with the ones it overlaps,
        // and a lookup is a binary search of the entries, so neither scans the copies.

        private struct Entry
        {
            internal object? Value;
            internal long Tick;
            internal int Claimant;
        }

        private sealed class CallCopies
        {
            internal readonly Dictionary<(object, Type), Entry> Copies = new(PathKeyIdentity.Instance);
            internal long Tick;
            internal long LastRefusal;

            // Disjoint (From, To] ranges of void ticks, in order.
            internal List<(long From, long To)>? Voided;

            internal bool IsVoid(long tick)
            {
                var voided = Voided;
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

            /// <summary>Voids every tick after this one up to now. Called under the lock.</summary>
            internal void VoidSince(long after)
            {
                var to = Interlocked.Increment(ref Tick);
                var voided = Voided ??= new List<(long From, long To)>();
                while (voided.Count > 0 && voided[voided.Count - 1].To >= after)
                {
                    after = Math.Min(after, voided[voided.Count - 1].From);
                    voided.RemoveAt(voided.Count - 1);
                }

                voided.Add((after, to));
            }
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CallFrame, CallCopies> _copies = new();

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CallFrame, CallCopies>.CreateValueCallback NewCopies =
            _ => new CallCopies();

        private static readonly ConcurrentDictionary<Type, bool> _claims = new();

        /// <summary>Whether the destination is constructed before anything is mapped into it.</summary>
        private static bool Claims(Type source, Type destination) =>
            ClaimsAny(destination) || Mapper.MadeBeforeItems(source, destination);

        private static bool ClaimsAny(Type destination) => _claims.GetOrAdd(destination, type =>
            (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            || (!typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null));

        private static long StartOf(PathFrame frame) => frame is ReusingFrame reusing ? reusing.Started : 0;

        /// <summary>What <see cref="TryReuse"/> returns when this branch now holds the claim.</summary>
        private static readonly object Claimed = new();

        /// <summary>
        /// The object the call already has for the instance, finished or still being filled, or
        /// <see cref="Claimed"/> when this branch now holds the claim on it. A hit is work, so it
        /// counts against the limit.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private object? TryReuse(object source, Type destination, PathFrame? parent)
        {
            if (BudgetOf(parent) is not { } call || !Mapper.SharesPair(source.GetType(), destination)) return null;

            var claims = Claims(source.GetType(), destination);
            if (!_copies.TryGetValue(call, out var state))
            {
                if (!claims) return null;
                state = _copies.GetValue(call, NewCopies);
            }

            var key = (source, destination);
            var me = Environment.CurrentManagedThreadId;
            object? copy = null;
            lock (state)
            {
                while (state.Copies.TryGetValue(key, out var entry))
                {
                    if (entry.Value != null)
                    {
                        if (state.IsVoid(entry.Tick))
                        {
                            state.Copies.Remove(key);
                            continue;
                        }

                        copy = entry.Value;
                        break;
                    }

                    // A claim this branch's own path holds is a reference back to an instance still
                    // being constructed, such as from a task its constructor waits on. Waiting
                    // would never end, so it goes the way of any reference back.
                    if (entry.Claimant == me || OnPath(parent, source, destination)) return null;
                    System.Threading.Monitor.Wait(state);
                }

                if (copy is null)
                {
                    if (!claims) return null;
                    state.Copies[key] = new Entry { Claimant = me };
                    return Claimed;
                }
            }

            Charge(call);
            return copy;
        }

        private static bool OnPath(PathFrame? frame, object source, Type destination)
        {
            for (; frame != null; frame = frame.Parent)
            {
                if (ReferenceEquals(frame.Source, source) && frame.Destination == destination) return true;
            }

            return false;
        }

        /// <summary>
        /// The destination a door was handed, or the list it is building, is the source's copy
        /// for the call it opened: no step on the path stands for it.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void KeepRoot(PathFrame call, object source, object destination, Type declared)
        {
            var type = destination.GetType();
            if (call is not CallFrame frame || !Mapper.SharesPair(source.GetType(), type)) return;

            // Under the declared type too: its members were planned for it, so a reference back
            // to the source asks for that type.
            var both = declared != type && Mapper.SharesPair(source.GetType(), declared);
            var state = _copies.GetValue(frame, NewCopies);
            lock (state)
            {
                state.Copies[(source, type)] = new Entry { Value = destination, Tick = Interlocked.Increment(ref state.Tick) };
                if (both) state.Copies[(source, declared)] = new Entry { Value = destination, Tick = Interlocked.Increment(ref state.Tick) };
            }
        }

        /// <summary>Gives up a claim that was never registered, and wakes anyone waiting on it.</summary>
        private static void Release(PathFrame? parent, object source, Type destination)
        {
            if (BudgetOf(parent) is not { } call || !_copies.TryGetValue(call, out var state)) return;
            lock (state)
            {
                if (state.Copies.TryGetValue((source, destination), out var entry) && entry.Value is null)
                {
                    state.Copies.Remove((source, destination));
                }

                System.Threading.Monitor.PulseAll(state);
            }
        }

        /// <summary>
        /// Called by a compiled map right after it constructs the destination, before it fills a
        /// member. Does nothing unless this map is the innermost one on the path.
        /// </summary>
        private void RegisterCopy(object source, Type destination, object copy)
        {
            var frame = _path.Value;
            if (frame is null || !ReferenceEquals(frame.Source, source) || frame.Destination != destination) return;
            if (BudgetOf(frame) is not { } call) return;

            var started = StartOf(frame);
            var state = _copies.GetValue(call, NewCopies);
            lock (state)
            {
                var key = (source, destination);
                var present = state.Copies.TryGetValue(key, out var entry);
                if (state.LastRefusal > started)
                {
                    if (present && entry.Value is null) state.Copies.Remove(key);
                }
                else if (!present || entry.Value is null || state.IsVoid(entry.Tick))
                {
                    state.Copies[key] = new Entry { Value = copy, Tick = Interlocked.Increment(ref state.Tick) };
                }

                System.Threading.Monitor.PulseAll(state);
            }
        }

        private T[] MapToSharedArray<T>(System.Collections.IEnumerable source)
        {
            if (!Mapper.MadeBeforeItems(source.GetType(), typeof(T[]))) return MapTo<T>(source).ToArray();

            var before = Ticks();
            var array = Mapper.NewArrayFor<T>(source);
            RegisterCopy(source, typeof(T[]), array);
            var items = MapTo<T>(source);
            if (Mapper.FillArray(items, array)) return array;

            VoidSince(before);
            return items.ToArray();
        }

        private HashSet<T> MapToSharedSet<T>(System.Collections.IEnumerable source)
        {
            if (!Mapper.MadeBeforeItems(source.GetType(), typeof(HashSet<T>))) return new HashSet<T>(MapTo<T>(source));

            var before = Ticks();
            var set = new HashSet<T>();
            RegisterCopy(source, typeof(HashSet<T>), set);
            try
            {
                Mapper.FillSet(MapTo<T>(source), set);
                return set;
            }
            catch
            {
                // The compiled map turns this into a default, so the map ends as if it finished.
                VoidSince(before);
                throw;
            }
        }

        private long Ticks() =>
            BudgetOf(_path.Value) is { } call && _copies.TryGetValue(call, out var state) ? Interlocked.Read(ref state.Tick) : 0;

        private void VoidSince(long after)
        {
            if (BudgetOf(_path.Value) is not { } call || !_copies.TryGetValue(call, out var state)) return;
            lock (state) state.VoidSince(after);
        }

        /// <summary>
        /// Keeps a finished copy that was not registered when constructed, such as a sorted set, or
        /// hands back the one another branch registered first.
        /// </summary>
        private static T? Keep<T>(PathFrame frame, object source, Type destination, T? mapped)
        {
            if (!frame.Checked || !Mapper.SharesPair(source.GetType(), destination)) return mapped;
            if (BudgetOf(frame) is not { } call) return mapped;

            var started = StartOf(frame);
            var state = _copies.GetValue(call, NewCopies);
            lock (state)
            {
                var key = (source, destination);
                var present = state.Copies.TryGetValue(key, out var entry);
                if (present && entry.Value != null && !state.IsVoid(entry.Tick)) return (T)entry.Value;
                if (present) state.Copies.Remove(key);
                if (mapped != null && state.LastRefusal <= started)
                {
                    state.Copies[key] = new Entry { Value = mapped, Tick = Interlocked.Increment(ref state.Tick) };
                }

                System.Threading.Monitor.PulseAll(state);
            }

            return mapped;
        }

        /// <summary>
        /// For an exception leaving a map: no copy that may lead to its half-filled object stays
        /// reachable for the rest of the call. False, for a filter.
        /// </summary>
        private static bool Abandon(PathFrame frame, object source, Type destination)
        {
            if (BudgetOf(frame) is { } call && _copies.TryGetValue(call, out var state))
            {
                lock (state)
                {
                    state.VoidSince(StartOf(frame));
                    if (state.Copies.TryGetValue((source, destination), out var entry) && entry.Value is null)
                    {
                        state.Copies.Remove((source, destination));
                    }

                    System.Threading.Monitor.PulseAll(state);
                }
            }

            return false;
        }

        /// <summary>A reference refused while its instance was building its constructor arguments.</summary>
        private static void Refused(PathFrame? parent, object source, Type destination)
        {
            if (BudgetOf(parent) is not { } call) return;

            var refused = parent;
            while (refused != null && !(refused.Checked && ReferenceEquals(refused.Source, source) && refused.Destination == destination))
            {
                refused = refused.Parent;
            }

            var state = _copies.GetValue(call, NewCopies);
            lock (state)
            {
                state.LastRefusal = Interlocked.Increment(ref state.Tick);
                state.VoidSince(refused is null ? 0 : StartOf(refused));
                System.Threading.Monitor.PulseAll(state);
            }
        }

        /// <summary>
        /// Counts one element of a collection that has no object built for it, under the call on
        /// the path.
        /// </summary>
        private void ChargeElement(PathFrame? frame)
        {
            if (BudgetOf(frame) is { } call) Charge(call);
        }

        // Counts charged on this thread, by any factory mapper. An element's map is measured by
        // it: the call's own count also moves with maps on other threads under the call.
        [ThreadStatic]
        private static int _charges;

        /// <summary>
        /// Counts an element its map counted nothing for, under the call on the path. An element
        /// whose object was built, or reused, was counted then, so one object costs one.
        /// </summary>
        private void ChargeUnbuilt(PathFrame? frame, int mark)
        {
            if (_charges == mark) ChargeElement(frame);
        }

        /// <summary>This mapper's fill for a collection with no setter.</summary>
        private sealed class Fill : ElementFill
        {
            private readonly MapperInstance _owner;

            internal Fill(MapperInstance owner) => _owner = owner;

            internal override int Mark => _charges;

            internal override void ChargeUnbuilt(int mark) => _owner.ChargeUnbuilt(_owner._path.Value, mark);

            internal override TDest? Map<TDest>(object item) where TDest : default => _owner.MapTo<TDest>(item);
        }

        private static void ForgetCopies(PathFrame frame)
        {
            if (frame is CallFrame call && _copies.TryGetValue(call, out _)) _copies.Remove(call);
        }

        /// <summary>Puts the map on the path, or refuses it with null.</summary>
        /// <remarks>
        /// Kept out of <see cref="MapTo{T}(object)"/>, which runs once per level of a deep graph: its
        /// locals there made each level take more stack, and a chain the stack guard let through
        /// whole was cut short.
        /// </remarks>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private PathFrame? Enter(object source, Type destination, PathFrame? parent, bool claimed)
        {
            // A claim this branch took and will not register is given up here, on the way out.
            try
            {
                var frame = Enter(source, destination, parent);
                if (frame is null && claimed) Release(parent, source, destination);
                return frame;
            }
            catch
            {
                if (claimed) Release(parent, source, destination);
                throw;
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private PathFrame? Enter(object source, Type destination, PathFrame? parent)
        {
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
                var root = new CallFrame(source, destination, parent, depth, isChecked) { Free = Mapper.IsPlainType(sourceType) ? 1 : 0 };
                Mapper.FactoryCallOpened();
                frame = root;
            }
            else if (checksInstances && _preserve)
            {
                var state = _copies.GetValue(call, NewCopies);
                frame = new ReusingFrame(source, destination, parent, depth, isChecked, call, Interlocked.Increment(ref state.Tick));
            }
            else
            {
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
            _charges++;
            if (Interlocked.Increment(ref call.Objects) <= limit) return;

            Trip(call, limit, _preserve);
        }

        /// <summary>
        /// Counts one destination object about to be built, under the call on the path. The door's
        /// own plain root, or a plain item of the collection passed in, is the caller's and is not
        /// counted: the door marks it on the call's frame just before it is built.
        /// </summary>
        private void ChargeBuilt()
        {
            var frame = _path.Value;
            if (frame is null) return;
            if (frame is CallFrame root && Volatile.Read(ref root.Free) > 0 && Interlocked.Decrement(ref root.Free) >= 0) return;
            if (BudgetOf(frame) is { } call) Charge(call);
        }



        private Expression Charged(Expression construction) =>
            Expression.Block(construction.Type, Expression.Call(Expression.Constant(this), ChargeBuiltMethod), construction);

        private static readonly MethodInfo ChargeBuiltMethod =
            typeof(MapperInstance).GetMethod(nameof(ChargeBuilt), BindingFlags.NonPublic | BindingFlags.Instance)!;

        // Its own method: a lambda capturing the limit in Charge cost a closure on every count.
        private static void Trip(CallFrame call, int limit, bool preserving)
        {
            MaxObjectsPerCallException hit;
            lock (_hits)
            {
                if (!_hits.TryGetValue(call, out hit!))
                {
                    hit = Mapper.TooManyObjects(limit, preserving);
                    _hits.Add(call, hit);
                }
            }

            Mapper.FactoryTripped(hit);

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
            if (frame is not CallFrame call) return;

            // A static call under this one that reached its limit throws it here too, even when
            // a getter in between caught it.
            var underneath = Mapper.FactoryCallClosed();
            if (Volatile.Read(ref call.Objects) > _options.MaxObjectsPerCall && HitOf(call) is { } hit)
            {
                ExceptionDispatchInfo.Capture(hit).Throw();
            }

            if (underneath != null) ExceptionDispatchInfo.Capture(underneath).Throw();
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
            Mapper.FactoryCallOpened();
            Opened(call);
            if (onPath) _path.Value = call;
            return call;
        }

        private void CloseCall(PathFrame call)
        {
            if (ReferenceEquals(_path.Value, call)) _path.Value = call.Parent;
            Closed(call);
            if (_preserve) ForgetCopies(call);
            ThrowIfHit(call);
        }

        private void Leave(PathFrame frame, PathFrame? restore)
        {
            _path.Value = restore;
            Closed(frame);
            if (_preserve) ForgetCopies(frame);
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
        private class BudgetedFrame : PathFrame
        {
            internal readonly CallFrame Call;

            internal BudgetedFrame(object source, Type destination, PathFrame? parent, int depth, bool isChecked, CallFrame call)
                : base(source, destination, parent, depth, isChecked)
            {
                Call = call;
            }
        }

        /// <summary>A frame for an instance whose copy is reused, with the tick it started at.</summary>
        private sealed class ReusingFrame : BudgetedFrame
        {
            internal readonly long Started;

            internal ReusingFrame(object source, Type destination, PathFrame? parent, int depth, bool isChecked, CallFrame call, long started)
                : base(source, destination, parent, depth, isChecked, call)
            {
                Started = started;
            }
        }

        /// <summary>
        /// The outermost frame of a call: a map with no call above it, a list, or a map onto an
        /// existing destination. Holds the objects the call has built; past the limit, the
        /// exception it threw is in <see cref="_hits"/>.
        /// </summary>
        private sealed class CallFrame : PathFrame
        {
            internal int Objects;

            // One while the plain root the call was handed is about to be built, which is not counted.
            internal int Free;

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
            if (!IsOnPath(parent, source, destination)) return null;

            if (checksInstances && _preserve) Refused(parent, source, destination);
            return "[Mapsicle] Circular reference reached, the same instance is already being mapped";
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

            // A list this call shares is registered before it is filled.
            if (_preserve) RegisterCopy(source, typeof(List<T>), result);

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
            var first = true;
            var unsettled = false;
            var mark = 0;

            // The frame of the item being mapped. The list's own context is put back as soon as
            // the item's map returns or throws, so the enumerator's MoveNext and Dispose run on
            // the list's path, not the item's.
            var holds = UsesPathCache;
            if (holds) (_cache ??= new PathCache()).OpenMaps++;

            try
            {
                foreach (var item in source)
                {
                    // The call opens at the first element, null or not, so every element is
                    // counted: a source of nulls was enumerated without limit while the call
                    // waited for an item to open it.
                    if (first)
                    {
                        first = false;
                        if ((call = OpenCall(source, typeof(List<T>), context, onPath: false)) != null)
                        {
                            list = call;
                            if (_preserve) KeepRoot(call, source, result, typeof(List<T>));
                        }
                    }

                    // An element is counted when nothing was counted for it: a null, a refused
                    // repeat, a converted scalar. The previous one is settled here, once its map
                    // has returned, and the last one after the loop.
                    var counted = BudgetOf(call ?? context);
                    if (unsettled)
                    {
                        unsettled = false;
                        if (_charges == mark && counted != null) Charge(counted);
                    }

                    if (item is null)
                    {
                        if (counted != null) Charge(counted);
                        result.Add(default!);
                        continue;
                    }

                    unsettled = true;
                    mark = _charges;

                    // Same reason as the static Mapper: the cached delegate casts to one runtime
                    // type, so a mixed collection threw InvalidCastException on the first item of a
                    // different type. Map that item through its own delegate instead.
                    if (itemMapper is not null && item.GetType() != itemType)
                    {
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
                        // With PreserveReferences on, a collection item reached twice is one list.
                        perItem = Mapper.CanReachItself(itemType) || (_preserve && Mapper.SharesPair(itemType, typeof(T)));
                        if (!perItem && call != null)
                        {
                            _path.Value = call;
                            context = call;
                        }
                    }

                    if (!perItem)
                    {
                        // Built under the list's frame, which counts it.
                        result.Add(itemMapper(item)!);
                        continue;
                    }

                    if (_preserve)
                    {
                        // Under the list's frame, which carries the count, and off the path, so
                        // the list's own context is what is put back after the item.
                        result.Add(MapObject<T>(item, list, context)!);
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

                if (unsettled && _charges == mark && BudgetOf(call ?? context) is { } last) Charge(last);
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
                key, k => Mapper.BuildInPlaceMapper(k.Item1, k.Item2, null, BuildNestedMapCall, _fill ??= new Fill(this)));

            // The destination is not a level, so each member starts at the top: one count for all.
            var call = OpenCall(source, typeof(TDest), _path.Value);
            try
            {
                if (!typeof(TDest).IsValueType)
                {
                    if (_preserve && call != null) KeepRoot(call, source, destination!, typeof(TDest));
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
                var body = Charged(Mapper.WithFilledCollections(
                    WithCopyRegistered(init, sourceParam, sourceType, destType), sourceType, destType, typedSource, _fill ??= new Fill(this)));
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
                body = Charged(WithCopyRegistered(body, sourceParam, sourceType, destType));
                return Expression.Lambda<Func<object, T>>(body, sourceParam).Compile();
            }

            return Expression.Lambda<Func<object, T>>(Expression.Default(destType), sourceParam).Compile();
        }

        private static readonly MethodInfo RegisterCopyMethod =
            typeof(MapperInstance).GetMethod(nameof(RegisterCopy), BindingFlags.NonPublic | BindingFlags.Instance)!;

        /// <summary>This factory's register call, for a map of this pair whose copies are reused.</summary>
        private Expression WithCopyRegistered(Expression body, ParameterExpression source, Type sourceType, Type destType)
        {
            if (!_preserve || !Mapper.SharesPair(sourceType, destType)) return body;
            return Mapper.RegisteringCopy(body, source, destType, built => Expression.Call(
                Expression.Constant(this),
                RegisterCopyMethod,
                source,
                Expression.Constant(destType, typeof(Type)),
                Expression.Convert(built, typeof(object))));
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
                Expression toArrayCall = _preserve && Mapper.SharesPair(sourceType, destType)
                    ? Expression.Call(instanceExpr, SharedMethod(nameof(MapToSharedArray), targetItemType), call.Arguments[0])
                    : Expression.Call(typeof(Enumerable).GetMethod("ToArray")!.MakeGenericMethod(targetItemType), call);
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
                Expression collection = _preserve && destType == typeof(HashSet<>).MakeGenericType(targetItemType) && Mapper.SharesPair(sourceType, destType)
                    ? Expression.Call(instanceExpr, SharedMethod(nameof(MapToSharedSet), targetItemType), call.Arguments[0])
                    : Expression.New(fromEnumerable, call);
                var built = Expression.Convert(collection, destType);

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

        private static MethodInfo SharedMethod(string name, Type itemType) =>
            typeof(MapperInstance).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(itemType);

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

            var frame = _path.Value;
            foreach (System.Collections.DictionaryEntry entry in dictionary)
            {
                var mark = _charges;
                var key = MapTo<TKey>(entry.Key);
                if (key is not null) result[key] = entry.Value is null ? default! : MapTo<TValue>(entry.Value)!;
                ChargeUnbuilt(frame, mark);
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
