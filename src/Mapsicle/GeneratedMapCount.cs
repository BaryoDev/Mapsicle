using System.ComponentModel;

namespace Mapsicle
{
    /// <summary>
    /// Called by the code Mapsicle.SourceGen emits, so what it builds counts toward
    /// <see cref="Mapper.MaxObjectsPerCall"/>. Not meant to be called by hand.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static class GeneratedMapCount
    {
        /// <summary>
        /// Starts a mapping call for a generated extension, or joins the one already open, and
        /// counts the root as the runtime doors do.
        /// </summary>
        /// <typeparam name="TSource">The exact type of the source being mapped.</typeparam>
        /// <returns>Whether this started the call, in which case <see cref="Close"/> must end it.</returns>
        public static bool Open<TSource>() => Mapper.OpenGenerated<TSource>();

        /// <summary>Ends the call <see cref="Open{TSource}"/> started, and throws the limit if it was reached in it.</summary>
        public static void Close() => Mapper.ReleaseCall();

        /// <summary>Counts objects about to be built, or the elements of a list about to be filled.</summary>
        /// <param name="count">How many.</param>
        public static void Add(int count) => Mapper.ChargeGenerated(count);

        /// <summary>Maps an instance of a type derived from the declared one through the runtime mapper.</summary>
        /// <typeparam name="TDest">The destination type.</typeparam>
        /// <param name="source">The derived instance.</param>
        /// <param name="counted">Whether the list holding it has already counted it.</param>
        public static TDest? MapDerived<TDest>(object source, bool counted) =>
            counted ? Mapper.MapCountedElement<TDest>(source) : Mapper.MapTo<TDest>(source);
    }
}
