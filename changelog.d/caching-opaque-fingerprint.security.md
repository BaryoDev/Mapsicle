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
  `Uri`, `IPAddress`, `Half`, `Int128`, `UInt128`, `DateOnly` and `TimeOnly` are keyed by an exact
  text and still cached. `GenerateCacheKey` throws `NotSupportedException` for a source that is not
  cached, where it used to return a key shared with other sources.
- `MapToCachedAsync` no longer stores a destination whose state its public members do not show. A
  hit rebuilt from JSON could lack what the miss returned, and the check that compares the two could
  not see it.
