- Mapsicle.Caching could return one caller's mapped result to another. `MapToCachedAuto` and
  `CachedMapper` described a source by its public properties and fields, so two sources that
  differed only in a value keeping its state elsewhere got the same key, and the second was answered
  with the first's cached result. A `JsonElement` shows only `ValueKind` and a `BigInteger` only
  `Sign` and four flags, and the same held for `JsonNode`, for any type with a private field, for a
  `NameValueCollection` and for arrays of different shape. Apps that cache mapped results for
  sources carrying such members were affected. A source is now cached only when its public members
  are all of its state: a type with a private or internal field that is not a public C#
  auto-property's backing field is mapped on every call and never stored, and so are JSON values,
  streams, lazy sequences and arrays of more than one dimension. `BigInteger`, `Complex`, `Version`,
  `Uri`, `IPAddress`, `DateOnly` and `TimeOnly` are keyed by an exact text and still cached, and so
  are `Half`, `Int128` and `UInt128` in an app on .NET 8 or later.
- Two dictionaries or sets with the same items and different comparers shared one cached result, so
  a source whose set ignores case could be answered with a result mapped from one that does not. The
  comparer is now part of the key for `Dictionary`, `HashSet`, the sorted, concurrent and immutable
  collections and `Hashtable`. A collection whose comparer is neither the default nor one of the
  four fixed `StringComparer`s is mapped without the cache.
- A type is no longer treated as a framework collection because of its namespace. A type another
  assembly declares in `System.Collections.Generic` was described by its items alone, and so was a
  `Collection<T>` or `ReadOnlyCollection<T>` wrapped around a list with private state. Describing
  the sequence from `BlockingCollection.GetConsumingEnumerable()` took every item out of the
  collection and never returned. `BlockingCollection`, `ConcurrentBag`, `ObservableCollection`, the
  frozen collections and the non-generic `SortedList` are now mapped without the cache.
- `GenerateCacheKey` returned one key for two sources whose strings differed only in an unpaired
  surrogate, and `MapToCached` with that key gave the second source the first one's result. The key
  is now a hash of the UTF-16 text. **Every key `GenerateCacheKey` returns is different from the key
  an earlier version returned for the same source**, so entries stored under the old keys in a
  shared or distributed cache are not found again and expire on their own.
- `GenerateCacheKey` throws `NotSupportedException` for a source that is not cached. For a source
  with hidden state it used to return a key other sources shared. For a source whose public members
  did show all it holds (a property written by hand over a private field, a class with an event) the
  key it used to return was right, and that call throws now too.
- Two NaN values with different payloads, a decimal zero and negative zero, and an enum's -1 and 1
  under a culture whose negative sign is empty shared a key. They no longer do.
- A sequence type of your own was read to build its key, though the mapper copies it by reference
  and never reads it. It is now keyed by its public members and not read.
- `MapToCachedAsync` no longer stores a destination whose state its public members do not show, or
  one holding a dictionary or set whose comparer JSON does not carry. A hit rebuilt from JSON could
  lack what the miss returned, and the check that compares the two could not see it.
- Not covered: a cached result still shares with its source any member the mapper copied by
  reference (a `List<string>` both types declare, a nested object). If that source changes the
  member later, every caller served from the cache sees the change. A list's capacity is not part of
  the key, and neither is a `[CompilerGenerated]` attribute written by hand on a getter.
