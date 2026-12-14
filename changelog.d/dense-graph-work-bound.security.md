- **A call now throws `InvalidOperationException` once it has done `MaxObjectsPerCall` units of
  work (default 1,000,000).** One unit is each destination object the mapper builds, wherever it
  sits, each element of a collection it builds element by element that has no object built for it
  (a null, a converted scalar, a refused repeat, an item handed back as it is), and with
  `PreserveReferences` on each reference to an object already built. This holds for every type,
  not only types that can reach themselves, so a linear map over a million objects now throws by
  default: a list of 1,000,000 plain items maps and one more throws, and an order with five lines
  costs 6, so about 166,000 such orders fit. A DTO holding a converted list of more than a million
  scalars throws too. Raise `Mapper.MaxObjectsPerCall`, or
  `MapperOptions.MaxObjectsPerCall` for a `MapperFactory` mapper, or turn on `PreserveReferences`
  where the graph shares instances. Results under the limit are unchanged from 2.6.1. The items of
  a list or lazy sequence passed to any list door count as they are read, nulls included, so a
  lazy source stops at the limit. The elements of a collection with no setter count against the
  call of the mapper filling it, and a `MapperFactory` mapper fills it with its own settings. A
  collection handed over whole, such as a `List<int>` member into a `List<int>`, costs nothing,
  and so does the plain root of a single map. 20,000 orders with a customer and four lines each
  cost 120,000. A list of about 1,000 items that all point at one owner whose
  list holds them all reaches it, because each item's path through the owner is a copy: n(n + 1)
  in all.
  `PreserveReferences` builds that owner and each item once. Zero or a negative limit keeps the
  default rather than turning the limit off.
  2.6.1 refuses a repeat on the current path, but every other path is mapped, so a densely linked
  graph needs far more copies than it has objects. Twelve nodes that each link the other eleven
  did not return, and neither did a chain of 30 diamonds with no cycle at all (2^30 paths), or of
  30 distinct types that each lead twice to the next. The
  links are data, so whoever could add them decided whether the request returned. A tree or a
  list maps each object once, so a 100,000 node tree costs 100,000, a tenth of the limit.
  Every outermost call holds one count, shared by everything under it: the items of a list passed
  in, whatever their shape, the members of an object mapped onto an existing destination, maps a
  getter starts, and on `MapperFactory` maps started on other threads or tasks under the call. It
  is checked before each object is built, on `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, the
  list doors, `MapToArray`, `MapTo<T>(IDictionary<string, object?>)`, `Map(source, destination)`,
  `MapperFactory`, the fluent mapper and `MapWithConvention`. The collection helpers of the
  Dapper, Json, Validation, AspNetCore and Caching packages hold one count for all their items.
  The async ones that await each item in turn (`MapAndValidateAllAsync`,
  `MapCollectionToCachedAsync`) count each item on its own, because the count stays on the thread
  and an await can move to another: 20 items can build 20 times the limit. The limit is recorded on the call
  before it is thrown: a fallback that would turn a failure into null rethrows it when it or any
  inner exception is the limit, and the call throws it on its way out even when a getter or a
  task's caller caught it, so a call over the limit never returns a partial result. That holds
  between the two mappers too: a static call stopped inside a `MapperFactory` call stops the
  factory call, and the other way round. The message names both ways out. A partial
  result is never written where it would outlive the call either: the Caching package checks the
  limit before each memory or distributed cache write, `MapToJsonAsync` before it writes to the
  stream, and the Serilog package before it logs a success. `Map(source, destination)` writes
  into the caller's destination as it goes, so a call stopped by the limit leaves it partly
  written, as any exception thrown part way through always has.
