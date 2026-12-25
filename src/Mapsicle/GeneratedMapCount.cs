using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Mapsicle
{
    /// <summary>
    /// Called by the code Mapsicle.SourceGen emits, so what it builds counts toward
    /// <see cref="Mapper.MaxObjectsPerCall"/>. Not meant to be called by hand.
    /// </summary>
    /// <remarks>
    /// One per thread, holding what the thread's outermost mapping call has counted. Generated code
    /// reads it once and passes it along: reading a thread static for every object made a
    /// generated map about a sixth slower.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class GeneratedMapCount
    {
        // Set by a door whose items or members each start at depth zero, a list or a map onto an
        // existing destination, so they share one count instead of one each.
        internal bool Held;

        // PreserveReferences as the outermost call read it when it started.
        internal bool Preserving;

        // Objects built by the outermost call so far. Back to zero when that call ends: depth
        // returns to zero with no call held.
        internal int Objects;

        // MaxObjectsPerCall as HoldCall read it, zero when it has not: a volatile read for every
        // object is what Add avoids. Only Add uses it, and past it the setting itself decides.
        internal int Limit;

        // Set to one when the object about to be built is the plain root a single door was handed.
        internal int Free;

        // The limit, once the outermost call has reached it. Set before it is thrown, so a catch
        // that would turn a failure into a default rethrows it instead, whatever wraps it, and the
        // outermost call throws it on the way out even if something swallowed it.
        internal MaxObjectsPerCallException? LimitHit;

        // The limit a factory call under this one reached, so this one throws it on its way out
        // even when a getter between them swallowed it.
        internal MaxObjectsPerCallException? FactoryLimitHit;

        // The source a typed door was handed when it is of a type derived from the declared one.
        internal object? DerivedRoot;

        internal GeneratedMapCount()
        {
        }

        /// <summary>The count of the thread this is read on.</summary>
        public static GeneratedMapCount Current => Mapper.ThisCall;

        /// <summary>Whether a root of this type is the caller's own object, which costs nothing when it starts a call.</summary>
        /// <param name="source">The exact type of the root.</param>
        public static bool IsFreeRoot(Type source) => Mapper.IsPlainType(source);

        /// <summary>Starts a mapping call, or joins the one already open, and counts the root as the runtime doors do.</summary>
        /// <param name="freeRoot">What <see cref="IsFreeRoot"/> says of the root's type.</param>
        /// <returns>Whether this started the call, in which case <see cref="Close"/> must end it.</returns>
        public bool Open(bool freeRoot)
        {
            if (!Mapper.HoldCall(this))
            {
                Mapper.ChargeBuilt();
                return false;
            }

            if (!freeRoot) Objects = 1;
            return true;
        }

        /// <summary>Ends the call <see cref="Open"/> started, and throws the limit if it was reached in it.</summary>
        public void Close() => Mapper.ReleaseCall(this);

        /// <summary>Counts objects about to be built, or the elements of a list about to be filled.</summary>
        /// <param name="count">How many.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(int count)
        {
            // Unsigned, so a sum past int.MaxValue is over the limit and not under it.
            var total = unchecked(Objects + count);
            if (unchecked((uint)total) > (uint)Limit) Mapper.ChargeGenerated(this, count);
            else Objects = total;
        }

        /// <summary>Maps an instance of a type derived from the declared one through the runtime mapper.</summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The derived instance.</param>
        /// <param name="counted">Whether the list holding it has already counted it.</param>
        public TDest? MapDerived<TDest>(object source, bool counted) =>
            counted ? Mapper.MapCountedElement<TDest>(source) : Mapper.MapTo<TDest>(source);
    }
}
