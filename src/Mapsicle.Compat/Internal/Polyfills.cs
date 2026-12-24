[assembly: CLSCompliant(true)]

#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
#endif

namespace AutoMapper.Internal
{
    /// <summary>What netstandard2.0 lacks and this package needs on every target.</summary>
    internal static class Compatibility
    {
        internal static bool AddIfMissing<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key, TValue value)
        {
            if (dictionary.ContainsKey(key))
            {
                return false;
            }
            dictionary.Add(key, value);
            return true;
        }

        internal static TValue Find<TKey, TValue>(this Dictionary<TKey, TValue> dictionary, TKey key) =>
            dictionary.TryGetValue(key, out var value) ? value : default;

        internal static int Combine(int first, int second) => unchecked((first * 397) ^ second);

        internal static int Hash<T>(IEnumerable<T> items)
        {
            var hash = 17;
            foreach (var item in items)
            {
                hash = Combine(hash, item == null ? 0 : item.GetHashCode());
            }
            return hash;
        }
    }
}
