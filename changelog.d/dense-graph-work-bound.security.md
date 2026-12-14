- **A call now throws `InvalidOperationException` once it has mapped `MaxObjectsPerCall` objects
  of types that can reach their own type (default 1,000,000).** Results under the limit are
  unchanged from 2.6.1. A list of about 1,000 items that all point at one owner whose list holds
  them all reaches it, because each item's path through the owner is a copy: n(n + 1) in all.
  There are two ways out: raise `Mapper.MaxObjectsPerCall` or `MapperOptions.MaxObjectsPerCall`,
  or turn on `PreserveReferences`, which builds each object once. Zero or a negative value keeps
  the default rather than turning the limit off.
  2.6.1 refuses a repeat on the current path, but every other path is mapped, so a densely linked
  graph needs far more copies than it has objects. Twelve nodes that each link the other eleven
  did not return, and neither did a chain of 30 diamonds with no cycle at all (2^30 paths). The
  links are data, so whoever could add them decided whether the request returned. A tree or a
  list maps each object once, so a 100,000 node tree uses a tenth of the limit.
  Every outermost call holds one count, shared by everything under it: the items of a list passed
  in, whatever their shape, the members of an object mapped onto an existing destination, maps a
  getter starts, and on `MapperFactory` maps started on other threads or tasks under the call. It
  is checked before each object is built, on `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, the
  list doors, `MapToArray`, `MapTo<T>(IDictionary<string, object?>)`, `Map(source, destination)`,
  `MapperFactory`, the fluent mapper and `MapWithConvention`. The collection helpers of the
  Dapper, Json, Validation, AspNetCore and Caching packages hold one count for all their items.
  The async ones that await each item in turn (`MapAndValidateAllAsync`,
  `MapCollectionToCachedAsync`) count each item on its own. The limit is recorded on the call
  before it is thrown: a fallback that would turn a failure into null rethrows it when it or any
  inner exception is the limit, and the call throws it on its way out even when a getter or a
  task's caller caught it, so a call over the limit never returns a partial result. A partial
  result is never written where it would outlive the call either: the Caching package checks the
  limit before each memory or distributed cache write, `MapToJsonAsync` before it writes to the
  stream, and the Serilog package before it logs a success. `Map(source, destination)` writes
  into the caller's destination as it goes, so a call stopped by the limit leaves it partly
  written, as any exception thrown part way through always has.
