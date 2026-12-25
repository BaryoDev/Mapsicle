# Changelog

All notable changes to Mapsicle are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## Unreleased

The next major is 3.0.0 and its shape is settled rather than open, so it is written down here.

### 3.0.0: extension points become configuration, not code

Custom converters, hooks, ignores, naming conventions and `[MapFrom]` each modelled as data the
delegate builder reads, so the runtime engine consumes it when compiling and the generator consumes
the identical model when emitting. An extension added once then appears in both lanes and the
conformance suite proves they agree. The highest-value new surface is a pluggable resolver for
runtime-shaped inputs, so a third party can teach Mapsicle a `JsonElement`, an `IDataRecord` or a
`DynamicObject` without a core pull request.

This is a major because it reshapes public surface that consumers have written against, unlike the
generator, which adds to it. `[RequiresDynamicCode]` on the runtime fallback belongs here too: it is
additive in the API listing and can still turn a consumer's AOT build noisy, which is the kind of
change a major version exists to signal.

## [2.7.1] - Unreleased

### Security

- **`MaxObjectsPerCall` now bounds source-generated maps.** The objects and list items a generated
  pair builds cost what the runtime mapper charges for them, through `MapTo<T>(object)`, the typed
  door, the list doors and the generated extension. Three nested lists of 100 shared items stop at
  the limit instead of building 1,000,000 leaves. This closes the known gap in 2.7.0.
- **Rebuild every project that declares pairs with Mapsicle.SourceGen 2.7.1 and Mapsicle 2.7.1.** The
  generated code does the counting, so pairs compiled by an older generator, including those in a
  referenced library, stay uncounted until that project is rebuilt.

### Added

- Warning `MSG004`, reported once when the generator is newer than a Mapsicle 2.7.0 it compiles
  against and a declared pair builds more than its own object. The pairs still map, uncounted.
- `Mapsicle.GeneratedMapCount`, public because generated code calls it from your assembly. It is
  hidden from editors and not meant to be called by hand.

### Changed

- With `Mapper.PreserveReferences` on, the derived instances that one generated extension call passes
  to the core share one call, so the same instance reached twice is one object.

## [2.7.0] - 2026-12-25

### Security

- **A call now throws `InvalidOperationException` once it has done `MaxObjectsPerCall` units of
  work (default 1,000,000).** One unit is each destination object the mapper builds, wherever it
  sits. An element of a collection built element by element costs one only when no object is
  built for it: a null, a converted scalar, a refused repeat, or an item handed back as it is.
  With `PreserveReferences` on, each reference to an object already built costs one too. This
  holds for every type, not only types that can reach themselves, so a linear map over a million
  objects now throws by default. A list of 1,000,000 plain items maps and one more throws. An
  order with five lines costs 6, so about 166,000 such orders fit, and 20,000 orders with a
  customer and four lines each cost 120,000. A 100,000 node tree costs 100,000. A DTO holding a
  converted list of more than a million scalars throws too. A collection handed over whole, such
  as a `List<int>` member into a `List<int>`, costs nothing, and so does the plain root of a
  single map.
- The ways out are `Mapper.MaxObjectsPerCall`, `MapperOptions.MaxObjectsPerCall` for a
  `MapperFactory` mapper, and `PreserveReferences` where the graph shares instances. Zero or a
  negative limit keeps the default rather than turning the limit off. The limit changes no result
  under it.
- Why: 2.6.1 refuses a repeat on the current path, but every other path is mapped, so a densely
  linked graph needs far more copies than it has objects. Twelve nodes that each link the other
  eleven did not return, and neither did a chain of 30 diamonds with no cycle at all (2^30
  paths), or 30 distinct types that each lead twice to the next. The links are data, so whoever
  could add them decided whether the request returned. A list of about 1,000 items that all
  point at one owner whose list holds them all still reaches the limit, because each item's path
  through the owner is a copy. `PreserveReferences` builds that owner and each item once.
- Every outermost call holds one count, shared by everything under it: the items of a list passed
  in, counted as they are read, nulls included, so a lazy source stops at the limit; the members
  of an object mapped onto an existing destination; maps a getter starts; and on `MapperFactory`
  maps started on other threads or tasks under the call. A collection with no setter is counted
  against the call of the mapper filling it, and a `MapperFactory` mapper fills it with its own
  settings. The count is checked on `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, the list
  doors, `MapToArray`, `MapTo<T>(IDictionary<string, object?>)`, `Map(source, destination)`,
  `MapperFactory`, the fluent mapper and `MapWithConvention`. The collection helpers of the
  Dapper, Json, Validation, AspNetCore and Caching packages hold one count for all their items.
  `MapAndValidateAllAsync` and `MapCollectionToCachedAsync` count each item on its own, because
  the count stays on the thread and an await can move to another, so 20 items can build 20 times
  the limit.
- **Known gap: the limit does not bound a source-generated map.** A generated pair costs one unit
  for its own object when the runtime reaches it, and nothing for the objects and list items the
  generated code builds inside it. The generated extension that `order.MapTo<OrderDto>()` binds to
  costs nothing when `order` is exactly the declared type; an instance of a derived type goes to
  the runtime mapper and is counted. Three nested lists of 100 shared items still build 1,000,000
  leaves at a limit of 1,000, as in 2.6.1. An application is not affected when
  neither it nor a library it references declares a pair with `MapsicleGenerate` or
  `MapsicleGenerateAll`. Until generated code counts, planned for 2.7.1,
  generate no pair that can be reached in a source graph an outside caller can shape. Leaving only
  the root undeclared is not enough, because a generated pair nested under it still runs its
  generated code.
- The limit is recorded on the call before it is thrown. A fallback that would turn a failure
  into null rethrows it, and the call throws it on its way out even when a getter or a task's
  caller caught it, so a call over the limit never returns a partial result. This holds between
  the two mappers too: a static call stopped inside a `MapperFactory` call stops the factory
  call, and the other way round, on the same thread. A static call is one thread's, so a static
  map a task runs under a factory call is a call of its own, and so is a factory map a task runs
  under a static call. A partial result is never written where it would outlive the
  call: the Caching package checks the limit before each cache write, `MapToJsonAsync` before it
  writes to the stream, and the Serilog package before it logs a success.
  `Map(source, destination)` writes into the caller's destination as it goes, so a call stopped
  by the limit leaves it partly written, as any exception part way through always has.

### Added

- **`Mapper.PreserveReferences` and `MapperOptions.PreserveReferences`, off by default.** On, one
  call builds one destination object per source instance and destination type, for a type that
  can reach its own type, and a reference back to an instance still being mapped holds that
  object instead of null. 1,000 orders that share a customer build 1,001 objects with no null
  customer, nine nodes that each link the other eight build nine, and a list of such instances
  reached twice is one destination list. An instance of any other type is copied on each path,
  as with the setting off. The destination
  `Map(source, destination)` is handed and the list the outermost list door builds are the copies
  of their sources, and a typed map of a derived instance is what a reference back to it gets. A
  destination built through its constructor does not exist while its arguments are mapped, so a
  reference back to it from there stays null. A destination type with value equality, such as a
  record, is never shared and maps as with the setting off, because a cycle of them makes
  `GetHashCode` recurse until the process dies. The static setting is read once when the outermost
  call starts, the factory's when the mapper is created. The fluent mapper and source-generated maps
  do not read it. With the setting on, `MaxObjectsPerCall` also counts each reference to an object
  already built: 1,000 orders that share a customer cost 2,001. The result has cycles, so hashing or
  serializing it is the caller's to handle: System.Text.Json needs `ReferenceHandler.Preserve` or
  `ReferenceHandler.IgnoreCycles`, and `MapToJson` throws `JsonException` without one.
- **Known gap: `PreserveReferences` and an array or set inside itself.** With the static setting on,
  an array or set reached again from one of its own items is null on that item, such as a child
  whose `Siblings` is its parent's `Children`. With the setting off it is mapped again, without the
  child itself. A factory mapper gives the item an array or set of its own. A member declared as
  `List<T>`, `IList<T>` or `IEnumerable<T>` gets the one shared list. Planned for 2.7.1.

### Fixed

- The `Mapsicle.Dapper` overloads taking a `MapperConfiguration` reuse one mapper per configuration
  instead of calling `CreateMapper()` on every query, which rebuilt every mapping plan each time.
  Every query and map extension now fills a pre-sized list by index, so it allocates no more than
  the same query and loop written by hand.
- A list of a plain type mapped through `MapTo<T>(IEnumerable)` or `MapTo<List<T>>()` fills each
  element's public fields and getter-only collections. They came back empty, while the same
  element mapped on its own was filled.
- `MapTo<TSource, TDest>()` on a collection pair, such as `MapTo<List<Order>, List<OrderDto>>()`
  or `MapTo<Order[], OrderDto[]>()`, returned an empty list or a zero length array with nothing
  thrown, while `MapTo<TDest>(object)` mapped every item. The typed entry point had no collection
  branch. It now maps the items as the untyped one does, for lists, arrays, sets, dictionaries and
  the collection interfaces.
- A destination typed `Collection<T>` came back empty and one typed `ReadOnlyCollection<T>` threw
  `ArgumentNullException` at map time, as a member and at the top level, because both take an
  `IList<T>` in their constructor and the mapper looked for one taking `IEnumerable<T>`. Both are
  now filled, through `MapTo<T>(object)`, `MapTo<TSource, TDest>()` and `MapperFactory`, which
  used to leave such a member null.
- `MapTo<TSource, TDest>()` into a `SortedSet<T>` whose item type cannot be compared now returns
  null and logs the fallback, as `MapTo<T>(object)` does. It used to return an empty set.

## [2.6.1] - 2026-12-11

### Security

- A cycle that passes through a collection multiplied with every level. A customer whose orders
  each point back at it, the shape entity framework hands back, built 131,071 customer DTOs for
  two orders, and three orders did not return. Below `MaxDepth` the mapper checked nothing, so
  each order expanded the whole customer again. The number of orders is data, so whoever could
  add rows decided whether the request returned. A type that can hold its own type again, some
  members down, now has its instances checked against the current path from the first level, on
  `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, `MapperFactory` and the fluent mapper. The
  example maps one customer and its orders. **The member that points back at an instance already
  being mapped is now null**, where it used to hold nested copies down to `MaxDepth`: a node whose
  `Next` is itself maps to one node, not 33. The exception is a fluent pair that maps a type onto
  itself, `CreateMap<Node, Node>()`: it copies each instance once per call, and a member that
  points back holds the copy, so a child's `Parent` is the copied parent. A repeat is the same
  instance into the same destination type: the same source mapped into a second type on its own
  path is mapped. A cycle that closes through a class derived from a member's declared type, in
  that type's assembly, is caught the same way, a generic one such as `Dog<T> : Pet<T>` included,
  and so is one through a collection class of the caller's own that is mapped as an object (told
  from the framework's by the key its assembly is signed with, not its name). A derived class in
  another assembly than the member's declared type is not seen from that type. Where the derived
  class can reach its own type, the cycle is caught at its repeat: for owner, dog, owner, the
  owner is copied once more first. Where the declared type is a framework collection such as
  `List<int>`, it is not, and the cycle still stops at `MaxDepth`. A tree deeper than `MaxDepth` through lists, with no cycle in it, now maps whole
  instead of stopping at 32 levels, as long as the stack guards allow: the mapper still stops
  when the thread is close to running out of stack, or at 10,000 levels. On the static and fluent
  mappers, types that cannot reach their own type keep the depth counter and allocate nothing
  more. A `MapperFactory` keeps its path in an async local: each map, and each list item of a
  type that can reach itself, adds one frame, about 120 B. Tasks, parallel bodies and threads a
  map starts, list items included, each see the maps open when they started, not each other's,
  and a map through a second factory neither resets the first one's depth nor adds to it.
- `Mapsicle.Fluent`: a list, array, set or dictionary member whose type is the same on both sides
  was handed over whole unless every element was certain to have a pair. With
  `CreateMap<Admin, User>().ForMember(d => d.Password, o => o.Ignore())`, an `Admin` held in a
  `List<User>` came back as the same `Admin` with its password, while the same `Admin` in a member
  declared `User` was mapped and the password left out. The collection is now rebuilt when a pair
  for a derived type or an interface of the element can apply: each element a pair applies to is
  mapped through it, and every other element is the same instance it was. Such a member is a new
  collection instead of the source's own; a rebuilt `HashSet` or `Dictionary` keeps the source's
  comparer. **Not covered**: only a member holding exactly a `List<T>`, an array, a `HashSet<T>`
  or a `Dictionary<TKey, TValue>` is rebuilt. A list interface member holding an array is handed over whole. `Stack<T>`, `Queue<T>`, `LinkedList<T>`,
  `Collection<T>`, `ReadOnlyCollection<T>`, `ObservableCollection<T>`, `SortedSet<T>`,
  `SortedDictionary`, `ConcurrentDictionary`, `ReadOnlyDictionary`, the immutable collections, a
  subclass of `List<T>`, nested collections (`List<List<T>>`, `Dictionary<TKey, List<T>>`,
  `T[][]`) and elements or keys declared `object` are still handed over whole, as in 2.6.0, so a
  pair is not applied to what they hold.
- `Mapsicle.Fluent`: a dictionary key was handed over as it was whenever it already had the key
  type, so a pair that applied to it never ran. An `Admin` used as a key kept the password its
  pair ignores, in a member and at the top level, and a dictionary whose only configured type was
  its key was not rebuilt at all. Keys now go through the pair or converter that applies to them,
  and are kept as they are only when none does. When two source keys map to one destination key,
  whether or not either went through a pair, `Map` throws `InvalidOperationException` instead of
  letting the second entry replace the first.
- `Mapsicle.Fluent`: a destination with no parameterless constructor, such as a positional record,
  was built twice at every level when the configuration reached one of its members. The core
  built it whole with every nested member mapped by convention, and the fluent mapper then mapped
  those members again and dropped the first copy. The cost grew with the square of the depth: a
  chain of 400 records read one source property 80,600 times and allocated 5 MB, where the same
  chain of classes read it 400 times. Since the depth of a linked request body is data, a deep
  enough one cost seconds and gigabytes. Such a destination is now built once, through its
  constructor, with each nested member the configuration reaches mapped by the fluent mapper.
  Each member is mapped once, and a nested pair's `BeforeMap` and `AfterMap` run once for a
  member that is mapped and not at all for one a rule leaves out. A member with a setter that the
  pair ignores, gives a resolver or puts a `Condition` on gets what it got in 2.6.0: the
  constructor is given the value mapped by convention, and the rule is applied after it. A rule on
  a member with no setter does nothing, as in 2.6.0, so a collection with no setter that the
  constructor takes is mapped even under `Condition(_ => false)`. Such a collection is no longer
  cleared and filled again after the constructor. Handed the source's own list of the same type,
  that refill used to clear the source (2.6.0 did too); it is now a new list mapped through the
  pairs that apply to its elements. **Not covered**: a constructor parameter whose member has no
  setter is still mapped by the core when nothing else on the destination reaches the
  configuration, so a pair for its type is not applied to it (as in 2.6.0).
- `Mapsicle.Fluent`: an element of a collection given to a constructor, through a pair onto the
  same type, that leads back to an object still being constructed is now null, as a
  back-reference is elsewhere. The copy is recorded only once the constructor returns, so such an
  element started another copy at each level down to `Mapper.MaxDepth`, with the ignored member
  copied into every level below the first: a list that held its owner 8 times did not return.
  Each object is now constructed once (1 constructor call for an object that holds itself, 2 for
  two that hold each other), and the source is not changed. A constructor that rejects a null
  element throws its own exception for this shape, and one that keeps a read-only view holds the
  null. A collection with a setter, a record's for one, holds the copy instead, as in 2.6.0,
  unless it is filled while the object it leads back to is still being constructed: then it
  holds null too.
- `Mapsicle.EntityFramework`: `ProjectTo` selected the stored column for a member configured with
  `ResolveUsing` or `Condition`. With `ForMember(d => d.Password, o => o.ResolveUsing(_ => "***"))`
  the projection returned the password, and a member whose `Condition` was false came back filled,
  at the top level, in a nested pair and in a collection element, while `Map` on the same
  configuration returned the mask and nothing. Anyone projecting through a configuration that
  masks or withholds a member with either was affected. Both are delegates and cannot be put in a
  query, so such a member is now left out of the projection and keeps the value the destination
  type gives it, also when a `ResolveUsing` replaces an earlier `MapFrom` on the same member.
  `Mapper.Logger` names each one. **A member with a `Condition` that would have
  been true is left out too**, since the query cannot ask it. Use `MapFrom` with an expression for
  a member that has to be projected. **Not covered**: a nested member or a list whose type is the
  same on both sides is still projected as it is, so a pair onto that same type, such as
  `CreateMap<Customer, Customer>()` with an `Ignore`, is not applied to it (as in 2.6.0).
- `Mapsicle.Audit` and `Mapsicle.NamingConventions`: a fluent mapper wrapped in `CachedMapper` was
  treated as having no configuration. `MapWithAudit` reported a member the pair ignores as mapped
  and put its source value, a password for example, in the audit entry. `MapWithConvention` copied
  the ignored member into the result. Both now read the configuration of the mapper that
  `CachedMapper` wraps. Not covered: an `IMapper` wrapper of your own. Neither package can see
  the configuration behind one, so pass the fluent mapper or a `CachedMapper` to these two calls.

## [2.6.0] - 2026-12-08

### Changed

- The single-object performance gate now fails above 0.95x AutoMapper (it allowed 1.10x), and the
  README says which numbers CI enforces. The README no longer calls declared pairs "AOT clean", since
  publishing reports trim and AOT analysis warnings from the runtime fallback. The publish workflow
  requires the tagged commit to be on the default branch and a successful `ci.yml` run for it, and
  the unused `dry_run` input is removed.

### Fixed

- A `List<T>` or array mapped into a destination member typed `IList<T>`, `ICollection<T>`,
  `IEnumerable<T>`, `IReadOnlyList<T>`, `IReadOnlyCollection<T>` or `ImmutableList<T>` is now filled.
  The member stayed null through every entry point while `List<T>` and `T[]` members worked. The
  generated lane fills them too.
- `Dictionary<string, object?>.MapTo<T>()` into a positional record or a type with `required`
  members returned a `List<T>`, because the `where T : new()` constraint sent the call to the
  `IEnumerable` overload. The constraint is gone, and a type with no parameterless constructor is
  built through its public constructor with the most parameters, matched to keys by name. The
  approved API listing drops the constraint.
- `[MapFrom]` on a member the destination receives through a constructor parameter was not read.
  `record Account(string Name, [property: MapFrom("Verified")] bool IsAdmin)` read `IsAdmin` from
  the source where a class with the same attribute on a setter read `Verified`, through
  `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, `MapperFactory` and the dictionary `MapTo<T>`. The
  parameter now reads the member the attribute names. As behind a setter, a name the source does
  not have falls back to the member's own name on the compiled entry points and reads nothing on
  the dictionary one.

### Security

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
  collections and `Hashtable`. A collection is mapped without the cache when its comparer is not
  the default for its key type, one of the four fixed `StringComparer`s or
  `ReferenceEqualityComparer.Instance`, which is what EF Core gives a collection it creates.
- A type is no longer treated as a framework collection because of its namespace. A type another
  assembly declares in `System.Collections.Generic` was described by its items alone, and so was a
  `Collection<T>` or `ReadOnlyCollection<T>` wrapped around a list with private state. Describing
  the sequence from `BlockingCollection.GetConsumingEnumerable()` took every item out of the
  collection and never returned. These were cached and are now mapped without the cache:
  `BlockingCollection`, `ConcurrentBag`, `ObservableCollection`, `PriorityQueue`, the frozen
  collections, the non-generic `SortedList`, the immutable builders, `Hashtable.Synchronized`,
  `ArrayList.ReadOnly` and `Adapter`, `SortedSet.GetViewBetween`, and the `Keys` and `Values` of a
  `Hashtable` and of the sorted, read-only and immutable dictionaries.
- A type of your own built on a framework collection was keyed by what its enumerator yields. A
  `List<string>` subclass whose enumerator skips an item had one key for two sources that differ in
  that item, while the destination was handed the list with the item in it. Such a type is now
  mapped without the cache when it has an enumerator of its own or overrides a member of the
  collection.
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
- A sequence type of your own that is not built on a framework collection was read to build its
  key, though the mapper copies it by reference and never reads it. It is now keyed by its public
  members and not read.
- `MapToCachedAsync` no longer stores a destination whose state its public members do not show, or
  one holding a dictionary or set whose comparer JSON does not carry, which is every comparer but
  the default. A hit rebuilt from JSON could lack what the miss returned, and the check that
  compares the two could not see it. An entry 2.5.0 or earlier stored was written without that
  check, so it is no longer read: the first call for its key after the upgrade maps again, and
  replaces it when the result is one that is stored. A result that is not stored leaves the old
  entry in the cache, where it is not used.
- `Mapsicle.Caching`, not covered: a cached result still shares with its source any member the
  mapper copied by reference (a `List<string>` both types declare, a nested object). If that source
  changes the member later, every caller served from the cache sees the change. The key also leaves
  out a collection's capacity, the array behind an `ImmutableArray<T>`, the thread culture a sorted
  destination was filled under, and a `[CompilerGenerated]` attribute written by hand on a getter.
  It also leaves out whether two members hold one instance or two equal ones of a `string`,
  `Version`, `Uri` or `IPAddress`, which are keyed by their text.
- `Mapsicle.Fluent`: the configuration for a pair was skipped whenever that pair was reached as a
  member of another mapped type. `ForMember(d => d.Password, o => o.Ignore())` on the `User` to
  `UserDto` pair kept the password out of `Map<UserDto>(user)` and copied it into
  `Map<OrderDto>(order).Customer` and into every element of `order.Watchers`. Anyone relying on
  `Ignore`, `Condition`, `ResolveUsing`, `MapFrom`, `ConstructUsing`, `BeforeMap`, `AfterMap`,
  `Include`, `ReverseMap` or `CreateConverter` for a type that also appears inside another mapped
  type was affected, through `Map`, `Map(source, destination)` and the mapper registered by
  `AddMapsicle`. A nested member, an element of a list, array, set or collection interface, a
  dictionary value and a collection with no setter now map through the configured pair at any
  depth, including under a parent pair that has no `CreateMap`. A member declared as a base type
  goes through the pair for the instance it holds, as `Map<TDest>(object)` does at the top level.
- `Mapsicle.Fluent`: the same configuration was also skipped in three places at the top level.
  `Map<TSource, TDest>(source)` looked for a pair for `TSource`, so a `User` passed as its base
  class, as an interface or as `object`, and a struct passed as its nullable, was mapped by
  convention, and so was everything called through it (`MapTo<TSource, TDest>(mapper)` in
  `Mapsicle.Dapper`, `CachedMapper.Map<TSource, TDest>` and `MapWithConvention<TSource, TDest>`).
  `Map(source, destination)` looked for the exact pair for `TSource` and `TDest` only, so a
  derived instance skipped the pair registered for its base type, and a destination object of a
  derived type skipped the pair registered for that type. A converter to a nullable value type,
  such as `CreateConverter<decimal, decimal?>`, was not applied to a member of a nested pair. All
  three now follow the instance, as `Map<TDest>(object)` does, and `Map(source, destination)`
  follows the destination object as well.
- `Mapsicle.Fluent`: when an instance had no pair registered for its own type,
  `Map<TDest>(object)` used the first registered pair the instance could be cast to. With
  `CreateMap<Person, View>()` registered before `CreateMap<User, View>().ForMember(d => d.Password,
  o => o.Ignore())`, an `Admin` that derives from `User` went through the `Person` pair and the
  `Ignore` was skipped, and swapping the two lines changed the result. Anyone with two pairs onto
  one destination type, from two types of one inheritance chain or from a class and an interface
  it implements, was affected for instances of a type further down with no pair of its own. The
  order of registration is no longer looked at. On every entry point and for a nested member the
  pair that applies is the one for the instance's own type, and otherwise the nearest above it: a
  base class is as far as the steps up to it, an interface is as far as the class that brought it
  in, and of two interfaces at one distance the one that extends the other applies. When a pair
  for a class and a pair for an interface are equally near, the one registered for the type the
  caller named applies (`TSource`, or the declared type of the member, the collection's elements
  or the dictionary's values). A collection's own element type comes first: a `List<Member>` in a
  member declared `IEnumerable<IMember>` goes by `Member`, as it did. A collection held as one of
  a base element type, a `List<Owner>` in a member declared `IEnumerable<Member>`, goes by the
  element type its holder declares. That reaches one level: a `List<List<Owner>>` held as an
  `IEnumerable<IEnumerable<Member>>` is not settled by it. When the named type does not settle it
  the map throws an `InvalidOperationException` naming the pairs, the first time such an instance
  is mapped. Of two pairs registered for the same source type, one for the destination type asked
  for applies before one reached through `Include`. An included pair whose source type is nearer
  the instance applies first, as nearness does everywhere else.
- `Mapsicle.Fluent`: a pair whose destination is a struct or a record struct came back with every
  member at its default once the pair had a `CreateMap`, from `Map` and as a nested member or
  element. It is now mapped, and its configuration applies, at the top level and as a member, a
  list or array element and a dictionary value. A `BeforeMap` or `AfterMap` on such a pair still
  runs on a copy of the struct, so it cannot change the result. The core mapper builds the struct
  before the hooks run, so `BeforeMap` runs after the source's members have been read, and the
  source getter of a member the pair ignores is still called. The same holds for a class with no
  parameterless constructor, a positional record included.
- `Mapsicle.Fluent`: behaviour changes that come with these fixes. To tell whether an application is
  affected, look for a `CreateMap<A, B>` or a `CreateConverter<A, B>` where `B` is also the type of
  a member, a collection element or a dictionary value of another destination type.
  - Such a member used to be mapped by convention and now follows the configuration. A `MapFrom`
    that was silently skipped there now runs, and `BeforeMap` and `AfterMap` now fire each time a
    nested instance is mapped. An instance held in two places is mapped twice and its hooks run
    twice. The exception is a map from a type to itself, which copies an instance once per call.
  - `Map<TSource, TDest>(source)` and `Map(source, destination)` choose the pair for the type of
    the instance, not for `TSource`, and `Map(source, destination)` for the type of the destination
    object, not for `TDest`. The members it writes are still those of `TDest`, or of the pair's
    destination type when the pair is registered for a type below `TDest`. With `Include`,
    `Map<Animal, AnimalDto>(dog)` now returns the `DogDto` that `Map<AnimalDto>(dog)` already
    returned.
  - Two pairs that fit an instance equally, with no pair for the instance's own type and no named
    type to choose by, now throw where the first registered one was used.
  - A pair registered for a base class or an interface reads the members of that type and no
    others, on every entry point. `Map<TDest>(object)` used to read the instance's own members
    through such a pair, so `CreateMap<Person, View>()` applied to a `User` copied
    `User.Password` into a `View` with a `Password`. It no longer does, and a member only the
    derived type has is no longer copied through a base pair. A pair on an interface now reads
    members the instance implements explicitly, and does not read members the interface inherits
    from another interface. Configured pairs nested under the members that are read still apply.
  - With no pair that fits the instance, `Map(source, destination)` maps by convention from the
    instance's own type, as `Map<TSource, TDest>(source)` and `Map<TDest>(object)` already did. It
    read the members of `TSource` before, so a member only the instance's type has is now copied
    there when the destination has a member for it.
  - A member whose type is the same on both sides is still handed over by reference, unless a pair
    in the configuration applies to the instance it holds, such as a map from that type to itself.
    Then the member is mapped through the pair and the destination gets its own instance. Within
    one `Map` call each source instance is copied once: members that held the same object hold the
    same copy, and a child that points back at its parent points at the copy of the parent. Two
    members whose declared types pick different pairs for that object each get the copy their pair
    makes. One case loses a copy: a hook that runs in the map of one instance maps another
    instance onto an existing destination, and the map the hook runs in then fails. A later
    reference to that other instance in the same call gets a new copy. When the map that fails is
    the map of the instance itself, the destination it was mapped onto stays its copy. A
    destination handed in as `object`, `Map<TSource, object>(source, destination)`, is kept as
    the copy under `object`, so a member that points back at the source gets a second copy and
    not the destination. Past `Mapper.MaxDepth` levels, a member with a converter that holds the
    instance already being mapped and goes through a pair with a `ConstructUsing` comes back
    null: the instance is on the path and is taken for a cycle.
  - A member that is a struct of another type than its source used to be left alone. It is now
    mapped when a pair in the configuration applies to what the source member holds, and is left
    as it was otherwise. A cycle through such a pair stops at the depth limit with a struct at its
    default, where a class member would be null.
  - A `Condition` on a member that is itself a configured pair is asked before the member is
    mapped. When it is false the nested pair is not mapped and its hooks do not run, on `Map` and
    on `Map(source, destination)` alike.
  - How deep a chain with no cycle maps before the stack guard stops it has moved, because a
    nested pair now runs through the fluent mapper's frames. On a 1 MB stack on .NET 8 a chain
    through a member stops at 2,633 levels (1,566 on a first call and 6,438 on a warm one before),
    through a list at 586 (33 before), through a dictionary value at 610 (816 before) and through a
    collection with no setter at 805 (1,656 before). Nothing overflows the stack.
- `Mapsicle.Fluent`: cost of these fixes, measured on .NET 8 on arm64. A pair with no member that
  can reach a configured pair allocates what it did, and so does a configured pair with a nested
  configured member (88 B), a nested list of five (440 B) and the typed entry point (56 B). A nested
  configured pair takes longer for the same bytes, about 1.4 to 2 times: one nested member took 78
  ns where it took 55 ns, 65 ns against 37 ns onto an existing destination, a nested list of five
  242 ns against 143 ns and a nested list of 1,000 took 23.9 microseconds against 12.3. Four things
  allocate more. A struct element that goes through a pair is boxed once: a list of 100 struct
  elements allocates 4,880 B where it allocated 1,680 B for elements that came back empty. A
  destination that cannot be constructed empty and then filled, such as a positional record, is
  built whole by the core mapper and its nested configured members are then mapped a second time
  through the configuration: an order with ten lines, a product and an owner, all records, went from
  1,432 B to 4,264 B a call, and a chain of records 1,000 deep from 141 KB to 15.7 MB. With a
  converter to a type as common as `string` registered, the nested members of a pair the converter
  does not apply to are still checked for it on every call: a parent with one nested member and a
  list of three allocates the same 248 B and took about 250 ns where it took about 120 ns. A `Map`
  call that copies more than one instance through a map from a type to itself allocates one
  dictionary for the call, 248 B at four copies. One instance under two declarations that pick
  different pairs is copied once for each pair, and the second copy starts that dictionary: 384 B a
  call where the one shared copy was 64 B. A nested member that holds another runtime type than on
  the call before allocates 32 B to remember the plan for the new type.
- `Mapsicle.Fluent`, not mapped at all: a destination declared as a nullable struct stays null even
  when a pair onto the struct is configured (a `UserDto?` member, a `List<UserDto?>` and
  `Map<UserDto?>(user)`, where `UserDto` is a struct). Nothing is copied into it.
- `Mapsicle.Fluent`, still mapped by convention, with the element or member pair's configuration
  skipped: the elements of any destination collection other than `List<T>`, an array, `HashSet<T>`,
  a collection interface or `Dictionary<,>` (`Queue<T>`, `Stack<T>`, `LinkedList<T>`,
  `ObservableCollection<T>`, `SortedSet<T>`, `ConcurrentBag<T>` and `ConcurrentQueue<T>` among
  them), at the top level and nested alike. A member that reaches its destination only through a
  constructor parameter with no setter. The elements of a collection whose type is the same on both
  sides, when the only pair for them is registered from a derived type or an interface and not from
  the declared element type.
- `Mapsicle.Fluent`, left as it was: a nested member the core mapper has no rule for, even when the
  configuration could map it. A member declared as an interface stays null when its pair has a
  `ConstructUsing`, and a `List<string>` into a `List<Guid>` stays empty with a
  `CreateConverter<string, Guid>`. `Map<IUserView>(user)` and `Map<List<Guid>>(list)` at the top
  level apply both. A member of a value type goes through the converter registered for its
  declared type: a `Coin?` member that holds a value uses a `CreateConverter<Coin?, View>`, where
  `Map<Coin?, View>(coin)` unwraps the value and applies a pair for `Coin`. A member that is null
  stays null, and no converter is called for it.
- `[IgnoreMap]` was not honoured on a member the destination receives through a constructor
  parameter. A positional record such as `record Account(string Name, [property: IgnoreMap] bool IsAdmin)`,
  or a class with a constructor and a get-only `[IgnoreMap]` property, had the member filled from the
  source by `MapTo<T>(object)`, `MapTo<TSource, TDest>()`, `MapperFactory`, the dictionary `MapTo<T>`,
  the fluent `IMapper.Map`, and by `MapFromJsonElement` and `MapFromJsonDocument` in Mapsicle.Json.
  The parameter now gets the default it declares, or the default of its type when it declares none.
  You were affected if an `[IgnoreMap]` member is also a constructor parameter of a type with no
  public parameterless constructor (or, in Mapsicle.Json, a type built through `[JsonConstructor]`).
  A member behind a setter, a record struct and a `required` `init` member were not affected.
  The attribute is found through the property named like the parameter, a private property of a
  base class included. One shape is still filled: a constructor that takes `admin` and assigns it
  to an `[IgnoreMap] IsAdmin`. The constructor body is not read, so name the parameter after the
  property.
- The dictionary `MapTo<T>` passed a struct constructor parameter with no key in the dictionary
  what the struct's own parameterless constructor sets, where every other entry point passes the
  zeroed struct. It now passes the zeroed struct too, for a parameter that is not ignored as well:
  a struct whose constructor sets 7 arrives as 0 when its key is missing.
- `[IgnoreMap]` written on a virtual property was dropped when the destination type overrode that
  property, in two places: a pair declared with `[assembly: MapsicleGenerate]`, and
  `MapFromJsonElement` and `MapFromJsonDocument`. The runtime engine honoured it. Both now read the
  attribute from the overridden property. `[MapFrom]` on an overridden property was dropped by the
  generator the same way and is fixed with it.
- `MapFromJsonElement` and `MapFromJsonDocument` did not honour `[IgnoreMap]` at all when the
  options carried a `JsonSerializerContext` written by the System.Text.Json 8 generator (an app on
  net8.0, or on net6.0 with the 8.x package). That generator does not say which member a JSON
  property belongs to, and the attribute was looked for on that member only, behind a setter and a
  constructor alike. The member is now found by its JSON name, among the members the serializer
  itself reads: a property with a public getter or setter or `[JsonInclude]`, a field with
  `[JsonInclude]`, a public field under `IncludeFields`. Where two of those share a JSON name and
  one is marked `[IgnoreMap]`, as when a public `new` property hides an ignored one, the name is
  skipped on such a context. A context generated on net10.0 names the member and was not affected.
- `MapFromJsonElement` and `MapFromJsonDocument` filled a get-only `[IgnoreMap]` list or object
  through its getter when `JsonObjectCreationHandling.Populate` applied, by the option or by the
  attribute on the type or on the member. An ignored member is now replaced and never populated,
  so it keeps what it held.
- `MapFromJsonElement` and `MapFromJsonDocument` now throw `InvalidOperationException` instead of
  deserializing unchecked where the serializer contract has a property that names no member, can
  write, and has the JSON name of no member the serializer reads. A property with no setter is
  passed over when it cannot write: the type has a parameterless constructor and nothing asks the
  serializer to populate. Four cases throw. A property a resolver modifier adds under a name no
  member has, unless it is passed over. With a System.Text.Json 8 generated context, a property a
  resolver modifier renames to a name no member has. Every type of such a context in a net8.0 app
  published with NativeAOT, where the members are trimmed away. And in a net8.0 app trimmed
  without NativeAOT, a class of such a context that is built through a constructor with
  parameters and has a `[JsonIgnore]` property nothing else reads. Rooting the assembly that holds
  the types with `TrimmerRootAssembly` keeps the members in both trimmed cases. Not covered: with
  such a context a member is found by its JSON name, so a resolver modifier that removes one
  member's property and gives its name to the property of an `[IgnoreMap]` member has that member
  written.
- A JSON value of the wrong type under an ignored constructor member, such as `"isAdmin":"yes"`
  for a `bool`, used to throw `JsonException` and is now skipped, as it already was for a member
  behind a setter.
- With `RespectNullableAnnotations` on, an ignored constructor member of a non-nullable reference
  type whose parameter declares no default makes `MapFromJsonElement` and `MapFromJsonDocument`
  throw `JsonException` when the payload carries its key: the value is skipped and the parameter
  is left null. Give the parameter a default, or declare it nullable.
- In a net8.0 app trimmed without NativeAOT, an ignored constructor member of a System.Text.Json 8
  generated context gets the default of its type, not the default its parameter declares, when
  the payload carries its key. The trimmer removes the parameter's default. The payload value is
  skipped either way, and rooting the assembly with `TrimmerRootAssembly` keeps the default.

## [2.5.0] - 2026-10-06

### Changed

- `CachingExtensions.CreateEntityCacheKey` names types by namespace, declaring type and generic
  arguments instead of the short name, so `Billing.Invoice` and `Legacy.Invoice` no longer share a
  key. Every key it returns changes: `mapsicle:User:UserDto:1` is now
  `mapsicle:MyApp.User:MyApp.UserDto:1`. Entries stored under the old keys are missed, not misread,
  and expire on their own.

## [2.4.2] - 2026-10-02

### Fixed

- `Mapsicle.NamingConventions`: an acronym is one word, so `HTTPServerID` converts to
  `http_server_id` instead of `h_t_t_p_server_i_d`, and `user_id` fills `UserID`.
- `Mapsicle.NamingConventions`: names match on their letters and digits wherever the words break,
  so `address_line_1` fills `AddressLine1`. Non-ASCII letters are part of a word, so `straße_name`
  fills `StraßeName`.
- `Mapsicle.NamingConventions`: the `IMapper` overload of `MapWithConvention` fills a member that
  still holds its initial value. It used to test for `default(T)`, so a `string` initialised to
  `""`, a `bool` initialised to `true` or a list initialised to `new()` was never filled.
- `Mapsicle.NamingConventions`: the same overload leaves a member the mapper binds or a `MapFrom`
  resolves. A `MapFrom` that returned the default value used to be overwritten by the convention
  match.
- **A netstandard2.0 or .NET Framework project with `Mapsicle.SourceGen` installed builds again.**
  The generated file referenced `ModuleInitializerAttribute`, which those targets do not have, so the
  build failed with CS0234. The generator now declares an internal copy when the target has none.
  Below C# 9, which is where those targets start, the generated code failed with CS8370 and CS8627.
  The generator now emits nothing there, reports the new `MSG003` warning once, and every pair maps
  through the engine. Set `<LangVersion>9.0</LangVersion>` or later to generate.
- **A generated mapper now maps a derived instance the way the engine does.** A member declared
  `Animal` and holding a `Dog`, a `List<Animal>` or `Animal[]` element holding one, and a `Dog` behind
  a variable typed `Animal` were all mapped as `Animal`, so `Breed` came back empty where the engine
  fills it. Generated code now checks the runtime type and hands anything that is not exactly the
  declared type to the engine. A sealed type gets no check. Under NativeAOT, declare the derived pair
  too, or the call throws `NotSupportedException` instead of returning the base members only.
- **An array into a `List<T>` of the same class no longer shares the elements.** `Tag[]` into
  `List<Tag>` put the source instances in the list, where the engine builds a new `Tag` for each. A
  pair whose element class cannot be generated is now refused with `MSG001` and maps through the
  engine.
- **A collection whose destination element is an interface is refused.** An `IThing[]` into a
  `List<IThing>` put the source instances in the list, where the engine leaves each element null.
  The pair now gets `MSG001` and maps through the engine.

## [2.4.1] - 2026-09-29

### Fixed

- `ToProblemDetails` responds with `Content-Type: application/problem+json`, as RFC 9457 and
  `Results.ValidationProblem` do. It used `application/json`. The result is now a
  `ProblemHttpResult` rather than `BadRequest<ValidationProblemDetails>`; the body is unchanged.
- `MapCollectionFromJson` and `MapCollectionToJson` keep a null element in its position, as null,
  or as `default` for a non-nullable value type. They dropped it, which shifted
  every later element and broke callers that pair the output with the input.
- Dapper: rows from an untyped `Query()` and `QueryAndMap<dynamic, T>` map their columns. They came
  back as empty DTOs, because a `DapperRow` holds its columns behind `IDictionary<string, object>`
  and the extensions took the property path. Rows now go through the dictionary overload.
- EntityFramework: `ProjectTo` widens numbers the way `MapTo` does, so an `int` column into a `long`
  member projects the value instead of `0`. It uses the core's widening table, including the
  nullable forms, and still leaves narrowing unmapped.
- Serilog: `LogCacheStatus = false` leaves `IsCached` off the event, and `MapCollectionWithLogging`
  respects `LogLevel`. `MapWithLogging` no longer allocates more than `MapTo` when there is nothing
  to write: it cost 40 B a call more with no logger, 144 B more with a logger above Information,
  and 95 B more for a slow-mapping warning the logger filters out.
- Audit: `MapWithAudit` reports a member as mapped exactly when the mapper fills it, so a flattened
  `CustomerName`, a `[MapFrom]` member or a member filled from a public field reads as mapped with
  its source path, and a `long` into an
  `int` reads as unmapped. `Diff` and `WouldChangeOnMap` compare collections by their elements, skip
  indexers instead of throwing `TargetParameterCountException`, and no longer read private getters.
- `AssertMappingValid`, `GetUnmappedProperties` and Fluent's `AssertConfigurationIsValid` ask the
  mapper's own per-member binding instead of keeping their own matching rules. They accept a
  flattened member at any depth the mapper fills (`OuterMiddleLeafIso`), and reject a member the
  mapper drops: a narrowing `long` into `int`, or a name that only shares a prefix with a source
  member (`IdentityNumber` next to `Id`).

## [2.4.0] - 2026-09-28

### Changed

- An enum value with no named member now passes through as its number when mapping into another
  enum, on every lane including the generator, the way `"999"` already did from a string. It used
  to become member 0. A defined member with no counterpart in the destination still maps to the
  default, and so does an undefined value too wide for the destination's underlying type.
- Lossy conversions are no longer treated as widening: `int` or `long` into `float`, `long` into
  `double`, and an enum whose underlying type does not fit into `int` or `long`. Those members are
  now left unmapped, like any other narrowing. `int` into `double` and `decimal` still map.
- A collection member whose elements cannot convert (a `List<long>` into `List<int>`, or text that
  does not parse) is now left unmapped. It used to be filled with a default for every element.
- `MapperOptions.MaxDepth` on `MapperFactory` now means what it means on the static mapper: the
  depth past which circular references are checked. It used to truncate every chain at that depth,
  cycle or not.

### Fixed

- A property with a private getter (`public string Secret { private get; set; }`) was read and
  copied by every runtime lane and written into `ToDictionary`. Only a public getter is read now.
- Flattening (`CustomerName` from `Customer.Name`) now works in `Map(existing)`, static and factory.
  A path through a null writes the default.
- `MapperFactory` mapped an acyclic chain deeper than `MaxDepth` as truncated, never mapped a
  dictionary member, threw on a collection type it could not build, and skipped getter-only
  collections, fields and flattening in `Map(existing)`. It now follows the static mapper's rules
  for all of them.
- A struct member now maps into a class member, and `Map(existing)` into a struct returns the mapped
  copy instead of the unmapped one.
- **Fluent**: a pair with no `CreateMap` now maps exactly as the core mapper does. A boxed `5` into
  `int` gave 0, flattening was skipped, and a `HashSet`, a `Dictionary` or a struct destination came
  back empty. `HashSet`, `ISet`, `Dictionary`, `IDictionary` and `IReadOnlyDictionary` destinations
  are filled element by element through the configuration, so an `Ignore` on the element pair holds.
- **Fluent**: in-place `Map(source, destination)` copied a member only when both types matched
  exactly, so an `int` into a `long` and nested objects were skipped. It now uses the core
  conversion rules. An ignored member and a failed condition leave the destination's value alone.
- **Fluent**: `Include<TDerivedSource, TDerivedDest>()` now returns the derived destination. A
  `Dog` mapped to `AnimalDto` came back as a plain `AnimalDto`, and a derived `AfterMap` threw
  `InvalidCastException`. List elements dispatch the same way.
- **Fluent**: `CreateConverter` now applies to members, not only to the top-level pair, on the
  constructing and in-place paths. A `Money` member into a `decimal` stayed at its default, and into
  a `string` got `Money.ToString()`.
- **Fluent**: calling `AddMapsicle` more than once replaced the earlier configuration, dropping its
  maps and ignores. The calls now merge into one `MapperConfiguration`, and validation covers the
  merged result.

## [2.3.0] - 2026-09-25

### Added

- **AspNetCore**: `GetMappedRequest<TDest>()` and `TryGetMappedRequest<TDest>()` on `HttpContext`
  read the value `WithMappedRequest` and `WithValidatedMapping` mapped for the request.

### Fixed

- **AspNetCore**: `WithMappedRequest` and `WithValidatedMapping` overwrote the handler's typed
  parameter in `context.Arguments` with the mapped `TDest`. Minimal API binds each parameter to
  its declared type before the filter runs, so this threw `InvalidCastException` on every valid
  request. The filters now leave the handler's parameter alone and store the mapped value on
  `HttpContext.Items`; read it with the new `GetMappedRequest<TDest>()` (or
  `TryGetMappedRequest<TDest>()`) extension on `HttpContext`.
- **AspNetCore**: both filters resolved only `IMapper` from `RequestServices` and silently called
  `next()` when it was missing. An app wired up through Mapsicle.DependencyInjection's
  `AddMapsicle()` registers `IMapperInstance`, not `IMapper`, so validation never ran and invalid
  bodies got a 200. Mapper resolution now checks `IMapper`, then `IMapperInstance`, then falls back
  to the static `Mapper`, and validation always runs.
- An acyclic chain about 2,200 deep crashed the process with a `StackOverflowException`, which cannot
  be caught, because the only guard was a fixed depth of 10,000. Past `MaxDepth` the mapper now also
  checks the stack the thread has left and stops the way it already did at the fixed depth.
- Under NativeAOT a declared pair mapped as a `List` threw `ArgumentNullException` naming
  `property`, because the compiled list loop reads `List<T>.Count` and its indexer through reflection
  and the trimmer had removed them. It now maps each element through the generated mapper.
- Under NativeAOT an undeclared pair came back null from `MapTo`, `Map` onto an existing object wrote
  nothing, `MapperFactory` returned null and a dictionary filled zeros, all without an error. Each now
  throws `NotSupportedException` naming the pair and the attribute that fixes it. A new CI job
  publishes a NativeAOT binary and runs it.
- A value mapped on its own through `MapTo<TSource, TDest>()` or `MapperFactory` returned default
  instead of converting: `5.MapTo<int, long>()` gave 0, and so did an enum into an `int`. Both now
  use the same conversions as `MapTo<T>(object)`.
- `[IgnoreMap]` is now honoured on a getter-only collection, on a property whose source is a public field, and by Fluent in-place `Map`, which also now reads `[MapFrom]`; each of these copied the ignored value across.
- `Mapsicle.EntityFramework`: `ProjectTo` ignored `[IgnoreMap]` on nested destination members, so a
  field such as `Customer.Secret` was selected from the database and returned. Nested objects and
  collection elements are now built by the same code as the top level, which also makes a
  second level of nesting and a `List<TDest>` collection member project instead of coming back
  empty, and applies a fluent `Ignore()` configured for the nested pair.
- `Mapsicle.Json`: `MapFromJsonDocument` and `MapFromJsonElement` deserialize straight into the
  destination, so `{"isAdmin":true}` set an `[IgnoreMap]` `IsAdmin`. Both now deserialize with a
  copy of the options whose resolver drops the setter of every `[IgnoreMap]` member, nested ones
  included. The caller's options instance is not changed.
- `Mapsicle.NamingConventions`: `MapWithConvention` wrote `[IgnoreMap]` members, so `is_admin`
  filled an ignored `IsAdmin`. The `IMapper` overload also filled a member the configuration
  ignored with `ForMember(..., o => o.Ignore())`, because the mapper leaves it at its default and
  the convention pass reads a default as not yet mapped. `GetPropertyMappings` no longer lists
  `[IgnoreMap]` destination members.
- `Mapsicle.Audit`: `MapWithAudit` matched `[IgnoreMap]` members by name like any other, so an
  ignored `Password` was reported as mapped and the audit carried the source value the mapper had
  refused to copy. Ignored members, and on the `IMapper` overload members ignored in the
  configuration, are now reported as not mapped with no source value.
- Mapping from several threads no longer throws `NullReferenceException` while `UseLruCache` is toggled, `CacheInfo()` runs, or a small `MaxCacheSize` trims the typed cache under a collection map. The bounded cache fields were checked for null and then read a second time, and the collection path dereferenced a typed cache entry another thread had just reset.
- Mapsicle.Caching could return one caller's cached result to another. Auto keys named types by
  `Type.Name`, so destinations with the same name in different namespaces shared a key (and the
  second threw `InvalidCastException`), and the source hash was 48 bits of JSON that skipped
  `[JsonIgnore]` members and public fields. Keys now carry the full type identity and a SHA-256 of
  every public property and field of the source, and a hit is only returned when the stored
  description of the source matches exactly. `CachedMapper` instances over different inner mappers
  no longer share entries, and their keys are no longer the ones `GenerateCacheKey` returns, so
  evict them with `InvalidateAll`.
- `CachedMapper` and `MapToCachedAuto` no longer throw on a cyclic source or one deeper than 64
  levels. A source too large or unreadable to describe is mapped without the cache.
- `CachedMapper`, `MapToCachedAuto` and `MapToCached` without options work with a size limited
  `MemoryCache`. Entries they create now have a size of 1.
- A distributed cache hit could differ from the miss that stored it, since members the JSON
  serializer skips came back empty, and an entry stored for one destination type deserialized into
  another. A value is now stored only if it reads back identical, and a hit is accepted only for the
  type it was written for. Entries written by earlier versions are treated as misses.

## [2.2.0] - 2026-09-01

### The licence is now MIT

Mapsicle was MPL-2.0 and every package in this release is MIT. Sole copyright holder, no external
contributions to relicense, and every shipped dependency is already Apache-2.0 or MIT.

The reason is positioning rather than principle. Measured against the libraries people actually
migrate to, MPL-2.0 was the second least permissive licence in the group: Mapperly and Mapster are
both MIT and AutoMapper stays free below five million dollars of revenue. A weak copyleft still
triggers a legal review at companies where MIT does not.

MIT is compatible with MPL-2.0 in the direction that matters, so a consumer whose own project is
MPL-2.0 is unaffected.

### Deep graphs are no longer truncated

**This one lost data and neither test caught it.** A two hundred element chain with no cycle in it
came back holding thirty two elements, silently, because the depth counter reached `MaxDepth` and
gave up. A counter cannot tell a cycle from a deep graph and this treated them the same. Both source
generators return all two hundred; AutoMapper returns sixty four.

The counter now decides only when to *start* checking. Below `MaxDepth` nothing is tracked and
nothing is allocated, so the warm path is unchanged and the allocation budgets still pass. At the
ceiling the source instances on the current path start being recorded and mapping stops on a repeated
instance rather than on an arbitrary number: a cycle repeats within one loop of itself so it still
terminates promptly, and a long chain never repeats so it completes.

Verified across five shapes: self reference, self through a collection, mutual A to B to A, the EF
parent and child pair, and a two hundred deep acyclic chain. All four cycles terminate and the chain
now returns all two hundred.

### The source generator, measured against hand written code

`Mapsicle.SourceGen` emits a mapper at build time for any pair declared with
`[assembly: MapsicleGenerate(typeof(Order), typeof(OrderDto))]`. It is opt in per pair, the call site
does not change, and everything undeclared keeps mapping through the engine exactly as before.

**The result, and it is not the one this entry originally predicted.** This section used to say a
runtime mapper structurally loses to a source generator on throughput. On a nine type aggregate with
three levels of nesting, two collections, a widening, an enum into a string, an enum into a different
enum and two flattened paths, measured on an Apple M1 under .NET 8 Release against the same
projection written out by hand:

```
whole graph, Order into OrderDto        mean   vs hand written  allocated
hand written                          288.5 ns          1.00     1.41 KB
Mapsicle, pair declared               287.7 ns          1.00     1.41 KB
Mapperly 4.1.1                        312.8 ns          1.08     1.50 KB
Mapster 7.4.0                         313.7 ns          1.09     1.38 KB
Mapsicle, declared, untyped call      316.1 ns          1.10     1.41 KB
Mapsicle, nothing declared            519.5 ns          1.80     1.41 KB
AutoMapper 15.1.3                     715.8 ns          2.48     1.48 KB
```

Read the middle of that as a range, not a ranking: Mapperly and Mapster have swapped places between
runs and all three modern mappers sit inside ten percent of each other. What holds across every run
is the two ends. Every lane is checked against the hand written baseline member by member before a
timing is taken, because a mapper that drops a member is faster than one that does not.

**What the gap actually was.** Not the mapping. On a five member copy, hand written is 9.54 ns, the
typed overload is 12.32 and the untyped one is 27.96, running the identical delegate over the
identical object. The engine was spending most of a call deciding which delegate to invoke: a
`GetType`, a tuple key, a dictionary probe, a second probe for depth tracking, a cast and an invoke.
A fast lane already existed and cost the caller both type names at every call site. The generator's
contribution is letting the one argument call site reach it.

**Why the collection loop is written the way it is.** The emitted helper keeps the concrete type and
indexes it. Widening the parameter to an interface makes `foreach` box `List<T>`'s struct enumerator
and dispatch through it, which costs 38.5 ns and 120 bytes on four collections and is the entire gap
between the nearest competitor and hand written code.

**A cache pre-loader, not an engine swap.** The engine already separates how a mapper is made from
how it is used, so the generator replaces the factory and nothing else, registering through one
additive seam:

```csharp
Mapper.RegisterGenerated<TSource, TDest>(mapper, requiresDepthTracking);
```

No existing signature changes. Anyone who never installs the generator package sees no difference.

**What it emits.** Numeric widening, enum into a string, enum into a different enum matched by name,
`DateTime` into `DateTimeOffset`, nullable lifting, nested objects, `List<T>` and array collections,
and flattened paths four levels deep.

**What it refuses, and why each is a refusal rather than a gap.** A cyclic graph, because generated
code has no depth ceiling and the engine has one, so following one aborts the process where the
engine returns. A destination member with a non-public setter, a public field, or a getter-only
collection, because the engine fills all three and generated code cannot, so emitting the pair would
silently return less than the engine does. Anything into a string that is not an enum, because
invariant formatting belongs to `PropertyConversion`. A refused pair reports `MSG001`, the build
carries on, and the call site does not change.

**Both lanes are proven to agree.** The generator is a second implementation of the conversion rules,
which section 3 of CLAUDE.md forbids and section 3a licenses at a price: a conformance suite runs one
table of cases through the engine and the generated code and compares member by member, plus a
registry check that fails if a declared pair was not actually generated. That check is the one worth
having. Widening, nesting, collections and flattening all had passing tests before any of them was
emitted, because a refused pair falls back to the engine and the comparison then runs the engine
against itself.

**Also fixed in this release, all found by building the samples repository or by review.** Three
level flattening returned an empty string where AutoMapper and Mapperly both filled it. An enum
mapped into a different enum type returned the zero member. An overridden destination property was
emitted twice, breaking the consumer's build with CS1912. A struct source emitted a receiver the body
could not accept, CS1503. The enum alias ordering disagreed with the runtime rule. A nested member
kept a stale delegate after a later registration, and under the bounded cache a registration after a
first map never applied at all.

**Gated.** CI checks that generated code allocates no more than hand written, which is how the
collection regression shows up and is deterministic where a shared runner's clock is not. The 1.00
plus or minus 0.05 band runs under `--band` on an idle machine.

### Or let it find the pairs

Declaring pairs one at a time gets tedious past a handful, so `[assembly: MapsicleGenerateAll]` asks
the generator to walk this assembly's call sites for `.MapTo<TDest>()` and emit a mapper for every
pair whose source type it can read there. Nothing else changes.

It finds what the compiler can already see, which is the honest limit. A receiver typed `object` is
skipped, because that is precisely the case the runtime engine exists for. Anything resolved from
configuration, loaded from a plugin, or only ever mapped through `object` still needs naming.

The two doors work together and a pair reached both ways is emitted once. A scanned pair that cannot
be emitted reports `MSG002` at information level rather than `MSG001` at warning level: naming a pair
and getting a silent refusal is a broken promise, where turning one attribute on should not fill a
build log with notices about members nobody mentioned.

### Fixed in packaging

`Mapsicle.SourceGen` could not have shipped. The shared props turn on `IncludeSymbols` for every
package and an analyzer contributes no build output to symbolise, so `dotnet pack` produced the
nupkg and then exited 1 on `NU5017` for an empty snupkg. The publish workflow packs every project in
a loop, so the release would have stopped partway through with some packages built and some not.

A CI job now packs every packable project on every pull request, which is the check that would have
caught it. Verified for this release by packing all fourteen and installing `Mapsicle.SourceGen`
from a local feed into a fresh project: the generator runs, the mapper is emitted, and the values
come back correct.

The README also listed neither `Mapsicle.SourceGen` nor an install line for
`Mapsicle.DependencyInjection`. Both added, and a test reads the packable projects under `src` and
fails if one is missing from either place.


## 2.1.0

Two defects in `Mapsicle.Fluent`, one of them a control that did not hold, and a round of
performance work on the paths that were slowest. No public API changed.

### Fixed

- **A fluent configuration was ignored entirely when mapping a collection** (#53). A collection fell
  through to the core mapper, which knows nothing about a fluent configuration, so `ForMember`,
  `Condition`, `ResolveUsing` and `Ignore` were all skipped and the elements came back mapped by
  convention. `Ignore()` protected a single object and not a list of them, so a member excluded to
  keep it out of a DTO came back populated, with nothing raised and nothing logged. Elements now go
  through the same configured map one object does.
- **`Map<List<T>>` returned an empty list** (#53). Not null, not an exception, an empty list, from
  the call shape people arriving from AutoMapper write first. `Map<T[]>` returned the elements, so
  the two collection forms disagreed and the quiet one was the common one.
- **Mapping into a type with a parameterized constructor dropped every other member** (#52). The
  constructor parameters were matched and filled and the mapping stopped there, so every other
  writable member kept its initialiser, with nothing raised. That is the shape of most immutable
  DTOs and every positional record, so the result was a partially populated object that looked
  mapped. All four entry points did it, and all four are fixed by one implementation rather than
  the three copies that were there.

### Performance

Measured on an idle 4-core Ampere VM, medians of repeated runs.

- **A nested reference costs 26 ns per member per item, down from 66.** Each one went back through
  the untyped entry point for every member of every item, paying two dictionary lookups to reach a
  delegate that is the same one every time. A DTO with one nested member maps 1.62x faster and one
  with two maps 1.83x faster.
- **A complex object through `Mapsicle.Fluent` is at parity with AutoMapper, from 3.49x slower.**
  1,022 ns to 287, against AutoMapper's 285. Deciding whether any override applied walked every
  writable member asking three case-insensitive dictionaries about each, on every call; applying
  them wrote each member through `PropertyInfo.SetValue`; members with a custom mapping were
  resolved by convention first and then overwritten; and the converter, type map, collection shape
  and override plan were four separate lookups per map. All of it is settled once per pair per
  configuration version now. A hundred such objects is 1.21x AutoMapper, from 5.20x.
- **A `List<T>` is mapped by a loop compiled for its element type.** A hundred element collection
  goes from 2,999 ns to 2,175 on x64, which is 1.20x AutoMapper where it had been 1.06x slower, and
  1.09x on arm64. Mapping such a list spent roughly a fifth of its time on the loop rather than on
  the mapping. Seven loop shapes were measured in one process on both architectures first: indexing
  the typed list instead of the non-generic `IList` won nothing, writing through
  `CollectionsMarshal` instead of `Add` won nothing, and the library's own typed collection API was
  slower than the untyped one. Compiling the loop won. The element mapping is the same expression
  the single-object path compiles, not a second copy of it.

  Arrays keep the previous loop, and so do lists whose element type is `object`, an interface or
  abstract, because a loop compiled for a type no element actually is sends every element down the
  slower path: that measured 10.9x worse before it was guarded.
- Allocation for a fluent map fell from 424 B to 208 B.

### Changed

- **The claim gate measures with a job that can resolve what it reports.** It ran BenchmarkDotNet's
  ShortRun, three warmup iterations and three measured, which on a hosted runner gave a 99.9%
  interval of plus or minus 43 percent of the mean on a claimed difference of 7 percent. It could
  not have failed for its own reason. The collection bound moves from 1.60 to 1.15 as a result.
- **The README numbers are the ones the benchmarks produce.** The published 1.33x slower on
  collections was measured under ShortRun. At a job that reaches steady state it was parity, 1.07x
  slower on x64 and 1.04x faster on arm64, and the compiled list loop in this same release then
  took it to 1.20x and 1.09x faster. Deep nesting at 8.22x and ten-thousand-element collections at
  2.36x were not mentioned at all. The Large Collection row said 4 ms against 4 ms; the figures are
  0.48 against 1.13. arm64 figures are medians of repeated runs, because repeating an identical
  commit on that machine moved the Mapperly row by 36 percent.
- `Mapsicle.Fluent`'s cost is stated in the README and the migration guide, which recommended it
  without saying what it cost.
- CI runs the test suite on arm64 as well as x64 and Windows.

### Fixed in packaging

- **The logo rendered as raw text on nuget.org.** It was an `img` tag with a relative source. GitHub
  rendered it; NuGet does not allow raw HTML and the relative path would not have resolved there
  anyway. Three tests now read `README.md` the way NuGet does, because nothing did and the defect is
  only visible after publishing.

### Known and not fixed

- Mapping an array, or a list whose element type is `object`, an interface or abstract, keeps the
  previous loop and its previous cost (#48).
- `Mapsicle.Fluent` maps a collection element by element rather than through the compiled loop, so a
  hundred complex objects cost about 1.22x AutoMapper. A single one is at parity.

## [2.0.0] - 2026-08-29

Trust release. An adversarial audit of the core found ten defects under a fully green test suite,
four of them behaviours where AutoMapper returns the trusted answer and Mapsicle did not, one of
which crashed the host process. All ten are fixed. The rest of this release is the gates that stop
them coming back, because every one of these defects lived in a place nothing was looking.

If you map numbers through more than one entry point, map into collections other than `List<T>`,
map dictionaries, or run in more than one locale, read the breaking changes below before upgrading.

### Breaking

- **The dictionary entry point no longer parses values of the wrong type.** `{ "Age": "123" }` into
  an `int Age` now leaves the destination at its default instead of parsing to `123`. The documented
  rule has always been that a value of the wrong type is dropped rather than coerced, and the object
  entry point always honoured it, but the dictionary path ran `Convert.ChangeType` on anything
  `IConvertible`. The two doors disagreed about what "wrong type" meant, and someone controlling a
  dictionary (a parsed form post, a document, a header bag) could push values through conversions
  the object path refuses. Set `Mapper.CoerceDictionaryValues = true` to keep parsing, which is a
  reasonable choice for form posts and now uses the invariant culture.
  ([#27](https://github.com/BaryoDev/Mapsicle/issues/27))
- **Numbers and dates convert to strings using the invariant culture.** `1234.5m` now maps to
  `"1234.5"` everywhere. It previously read the ambient thread culture and produced `"1234,5"` under
  de-DE, so a mapper feeding serialisation or persistence wrote values another region read back as
  different numbers. ([#31](https://github.com/BaryoDev/Mapsicle/issues/31))
- **`MapperOptions.MaxDepth` refuses a value below 1 and keeps the default of 32.** Zero used to be
  accepted and disabled the mapper completely: the first depth check failed before any property was
  read, so every call returned the destination default with nothing logged and nothing thrown.
  `Mapper.MaxDepth` has always guarded this; the two are now consistent.
  ([#34](https://github.com/BaryoDev/Mapsicle/issues/34))
- **`CacheInfo().Hits` and `Misses` report real counts** under `UseLruCache` instead of always
  zero. Anything asserting they are zero under load will now fail, which is the point.
  ([#32](https://github.com/BaryoDev/Mapsicle/issues/32))
- **The package description no longer claims "2x faster than AutoMapper."** The README and the CI
  claims gate both put the typed path at about 1.4x, and an inflated claim on the tin costs more
  trust than it buys. ([#21](https://github.com/BaryoDev/Mapsicle/issues/21))

Four more changes fix silently wrong output. They are listed under Fixed rather than here, but code
written against the broken behaviour will see different results: in-place `Map` now performs
conversions it used to skip, record constructors now receive widened values instead of defaults,
non-`List` collection destinations are now populated instead of empty, and interface-typed source
members are now mapped instead of dropped.

### Fixed

- **A reference cycle through a collection crashed the process.** A type holding a `List` of itself
  with a back edge overflowed the stack and terminated the host with an uncatchable
  `StackOverflowException`. The predicate deciding whether a type needs cycle protection treated any
  `IEnumerable` property as harmless, so a type that recursed only through a collection was judged
  acyclic and depth tracking was skipped entirely. Because the ASP.NET Core helpers map on this
  path, a self-referential request body was a remote unauthenticated crash. A collection is now
  judged by what it holds rather than by being a collection.
  ([#22](https://github.com/BaryoDev/Mapsicle/issues/22))
- **In-place `Map` silently skipped conversions that `MapTo` performed.** Mapping `int 42` onto a
  `long` destination left it unchanged, while the same property pair through `MapTo` gave `42`.
  `Map` hand-rolled a reduced cascade covering only assignable types, nested classes and
  `ToString`, so widening numerics, enum to integer and nullable to non-nullable fell through
  untouched. Both the static and `MapperFactory` versions were affected.
  ([#28](https://github.com/BaryoDev/Mapsicle/issues/28))
- **Constructor and record parameters ignored numeric widening.** An `int 42` mapped into a record
  with a `long` parameter arrived as `0`, because a widening pair is not assignable in the CLR type
  system and the argument fell to `Expression.Default`. Records are the standard modern DTO shape,
  so this hit the most common destination. All three constructor paths now ask the shared cascade.
  ([#29](https://github.com/BaryoDev/Mapsicle/issues/29))
- **Collection destinations other than `List<T>` and arrays came back empty.** A `HashSet<string>`
  destination was constructed, populated with nothing, and returned non-null, so callers saw a
  mapped-looking destination that had silently lost every item. Collections are now built through
  their `IEnumerable<T>` constructor, which covers `HashSet`, `SortedSet`, `Queue`, `Stack`,
  `Collection`, `ObservableCollection` and `Dictionary`.
  ([#30](https://github.com/BaryoDev/Mapsicle/issues/30))
- **An interface-typed source member was dropped.** `IThing Item` into a concrete `Thing Item` was
  never attempted, because the nested-object branch tested `IsClass` and an interface is not a
  class, so the member read downstream as one the source did not have. The recursive map resolves
  the runtime type, so the declared type only has to be able to hold a mappable instance.
  ([#35](https://github.com/BaryoDev/Mapsicle/issues/35))
- **A `MapTo` overload was still selected by reflection ordering.** One of the two sites named in
  [#4](https://github.com/BaryoDev/Mapsicle/issues/4) was fixed and the issue closed; the other, in
  in-place `Map`, kept `GetMethods().First(...)`. Three public overloads satisfy that predicate and
  `Type.GetMethods()` does not guarantee order, so the right one was picked by luck on .NET 8.
  ([#39](https://github.com/BaryoDev/Mapsicle/issues/39))
- **`[MapFrom]` naming a property that does not exist behaved differently per entry point.**
  `[MapFrom("DoesNotExist")]` on a destination property called `Name` mapped the source `Name`
  through `MapTo<T>(object)` and returned null through `MapTo<TSource, TDest>()`. The typed path
  resolved the attribute with its own inline scan that matched only the named property, while every
  other path fell back to the destination member's own name. All paths now fall back, so an
  attribute pointing at a property that is not there degrades to ordinary convention matching
  instead of silently leaving the member unmapped. Found while collapsing the duplicated binding
  loops, not by the audit. ([#41](https://github.com/BaryoDev/Mapsicle/issues/41))
- **`LruCache.Count` drifted upward under concurrent misses.** `ConcurrentDictionary.GetOrAdd` may
  run the factory on several threads and keep one result, and the count was incremented by every
  thread whose factory ran rather than by the one whose value was kept. The count drifted
  permanently above the real size and the cache began evicting below its own capacity. Values are
  now held in a `Lazy<T>` and counted by the wrapper's reference identity, which also stops the
  losing threads compiling an expression tree that is thrown away.
  ([#25](https://github.com/BaryoDev/Mapsicle/issues/25), reported by
  [@ZakariaHogeschoolR](https://github.com/ZakariaHogeschoolR))
- **`CachedMapper.InvalidateAll()` did nothing.** It was an empty method whose only content was a
  comment saying memory caches cannot be cleared, while its documentation said it invalidates all
  cache entries. A caller who invoked it kept receiving stale mappings until they expired, with
  nothing to indicate the call had had no effect. It now removes the entries this mapper created.
  It deliberately does not call `MemoryCache.Clear()`, because the cache is normally resolved from
  the container and shared, so clearing it wholesale would evict entries belonging to components
  that have nothing to do with mapping.
- **The in-place `Map` shallow-copy contract is now documented and pinned by tests.** A
  directly-assignable reference-typed member is shared with the source rather than copied, on every
  entry point, so mutating the source afterwards reaches into the destination. This is deliberate
  and matches AutoMapper, but it was undocumented, which meant a caller pointing `Map` at a
  long-lived entity had no way to know. ([#33](https://github.com/BaryoDev/Mapsicle/issues/33))

### Added

- **`Mapsicle.DependencyInjection`**, a new package. `services.AddMapsicle()` registers a mapper
  with no configuration at all, then inject `IMapperInstance`. The only registration before this
  lived in `Mapsicle.Fluent` and both overloads demanded a configuration callback, so a library
  whose argument is that no configuration is needed could not be registered without writing some.
  It is a separate package because the core declares no dependencies and a CI gate enforces that.
  ([#44](https://github.com/BaryoDev/Mapsicle/issues/44))
- **A package icon.** All twelve packages listed on nuget.org with no mark. `assets/logo.svg` is
  the master; `assets/icon.png` is the 128px raster NuGet requires, downscaled from a 512 render
  because rasterising that detail directly at 128 comes out muddy. `PackageIcon` is wired once in
  `src/Directory.Build.props` and inherited by every package. A pack gate fails if the icon is
  absent from the nupkg or undeclared in the nuspec, because NuGet quietly lists a placeholder
  rather than refusing the push. The listing reads its icon from the newest version, so it appears
  with this release.
- **net10.0 across every package and test project.** net8.0 goes end of life on 10 November 2026 and
  two packages targeted it alone. The suite runs on both runtimes.
  ([#24](https://github.com/BaryoDev/Mapsicle/issues/24))
- **XML documentation in every package.** `GenerateDocumentationFile` was set nowhere, so all twelve
  packages shipped without it and gave consumers bare signatures in IntelliSense. The doc comments
  had been written the whole time and were discarded at build. Turning it on raised 258 warnings
  across 43 public members, all of which are documented rather than suppressed.
  ([#43](https://github.com/BaryoDev/Mapsicle/issues/43))
- `Mapper.CoerceDictionaryValues`, opting the dictionary path back into parsing wrong-typed values,
  invariantly. ([#27](https://github.com/BaryoDev/Mapsicle/issues/27))

### Verification

The defects above all shipped under a green suite, so this release adds the checks that would have
caught them. Each was confirmed capable of failing before being trusted.

- **An entry-point conformance matrix.** One conversion table run through every public door,
  asserting they agree. Three of the ten audit findings were the same shape, one door converting
  where another did not, and no test asked that question because the suite is organised by feature
  rather than by entry point. Six rows failed when it was written.
  ([#38](https://github.com/BaryoDev/Mapsicle/issues/38))
- **The AutoMapper head to head runs in CI.** The claim that Mapsicle can be trusted at least as
  much as AutoMapper had been checked once, by hand, during an audit. It now fails the build if
  Mapsicle is worse on any row, including hostile input.
  ([#37](https://github.com/BaryoDev/Mapsicle/issues/37))
- **The netstandard2.0 assemblies are tested.** They were compiled, packed and published without a
  test ever loading them, because every test project resolved the net8.0 asset. A dedicated project
  forces the netstandard2.0 asset and asserts it really loaded it before asserting anything else.
  ([#23](https://github.com/BaryoDev/Mapsicle/issues/23))
- **A public API baseline.** Section 7 of CLAUDE.md promises no public member changes within a
  major version and nothing checked it. The surface of all thirteen packages is now compared against
  a committed baseline, captured in 2.0.0 because a major version is the window where breaks are
  allowed. ([#40](https://github.com/BaryoDev/Mapsicle/issues/40))
- **A coverage floor at 70%.** Coverage was collected by no CI job. Measuring it also revealed that
  five test projects did not reference `coverlet.collector`, so their suites produced no data at
  all: `Mapsicle.Validation` read 12.7% with twenty-seven passing tests against it purely because
  none of them were counted. The real figure is 74.6%, and overall is 71.7%.
  ([#42](https://github.com/BaryoDev/Mapsicle/issues/42))
- **A pack gate for XML documentation**, so it cannot quietly stop being shipped.

## [1.3.0] - 2026-08-21

Correctness release. Seven defects, two of which corrupted data silently and three of which threw
from inside a compiled delegate. If you map numbers, nullable references, or collections holding
more than one runtime type, this is worth taking.

### Fixed

- **Widening numeric conversions produced the destination default instead of the value.** Mapping
  `int 42` into a `long` gave `0`. Same for `int` to `decimal` and `decimal` to `double`. Nothing
  was logged and nothing threw, so the first sign was wrong data downstream. The cause is that
  `Type.IsAssignableFrom` is `false` for every widening pair, since the CLR type system has no
  notion of the implicit numeric conversions the C# language defines, so these fell out of the
  conversion cascade entirely. Narrowing stays unmapped, deliberately, and `double` to `decimal` is
  excluded because it throws on values outside decimal's range.
  ([#5](https://github.com/BaryoDev/Mapsicle/issues/5))
- **A null reference-typed source mapped to a `string` destination threw
  `NullReferenceException`** from inside the compiled delegate, with a stack trace naming
  `lambda_method` and not the property. It now yields `null`, which is what the mapper does
  elsewhere with a value it cannot produce, and what AutoMapper does. Seven call sites were
  unguarded. ([#2](https://github.com/BaryoDev/Mapsicle/issues/2))
- **A collection holding more than one runtime type threw `InvalidCastException`.** A
  `List<Animal>` containing a `Dog` and then a `Cat` failed on the second item, because the cached
  delegate is compiled for the first item's type and its first instruction is a cast. The odd item
  out now maps through its own delegate. ([#6](https://github.com/BaryoDev/Mapsicle/issues/6))
- **`AssertMappingValid` passed for properties the mapper never populates.** It reported
  `NameLength` as mapped from a `string Name`, because `Name` is a prefix and `string` has a
  `Length` property, while the mapper skips `string` sources outright. A validator that certifies
  an unmapped property is worse than no validator. Both now consult one rule.
  ([#3](https://github.com/BaryoDev/Mapsicle/issues/3))
- **`ClearCache()`, `CacheInfo()` and `MaxCacheSize` could not see the strongly-typed mapper
  cache.** It lived in a per-closed-generic static field, so `CacheInfo()` reported `0` with
  delegates cached, `ClearCache()` did not clear it, and it was never bounded. In an application
  closing generics over many type pairs that is permanent, unreportable retention. The fast path is
  still a static field read. ([#7](https://github.com/BaryoDev/Mapsicle/issues/7))
- **The recursive `MapTo` overload was selected by reflection ordering.**
  `GetMethods().First(...)` matched three public overloads and `GetMethods()` does not guarantee
  order, so nested mapping worked by luck. Selected by exact signature now.
  ([#4](https://github.com/BaryoDev/Mapsicle/issues/4))
- **The EF projection cache grew by one entry per `MapperConfiguration` and never shrank.** It was
  keyed partly on the configuration's identity hash, so an application building a configuration per
  request grew it for the life of the process. Projections now live in a `ConditionalWeakTable`
  keyed by the configuration and become collectable with it.
  ([#9](https://github.com/BaryoDev/Mapsicle/issues/9))

### Performance

- **`Mapsicle.Fluent`'s in-place `Map(source, destination)` no longer reflects on every call.** It
  performed two `GetProperties` allocations, a LINQ closure per destination property and a
  `PropertyInfo.SetValue` per assignment, every time. The pairing depends only on the two types, so
  it is resolved once and the assignment compiled: **616 B per call to 0 B**, and 198 ms to 62 ms
  per 100,000 calls. Ignores, conditions, custom mappings and the before and after hooks are still
  evaluated per call, so behaviour is unchanged. ([#8](https://github.com/BaryoDev/Mapsicle/issues/8))

### Changed

- **The conversion cascade is written once.** It existed in three copies, one per entry point, and
  they had drifted: two of the defects above lived in all three, and 1.2.3 shipped a mapper that
  dropped nested objects only when built by `MapperFactory`. Every call site now routes through
  `PropertyConversion`. ([#12](https://github.com/BaryoDev/Mapsicle/issues/12))
- **The README's performance table now matches what the benchmark measures, on two
  architectures.** It claimed 2.1x on single objects and rough parity on collections. Re-measured:
  1.37x on x64 Linux and 1.48x on arm64 macOS for single objects, and collections about a third
  slower than AutoMapper while allocating 19 percent less. The document had contradicted itself,
  since Known Limitations already said collections were slower.
  ([#16](https://github.com/BaryoDev/Mapsicle/issues/16))
- Package versions move to `Directory.Packages.props`. They were declared independently in thirteen
  test projects, so one advisory meant a sweep.
  ([#17](https://github.com/BaryoDev/Mapsicle/issues/17))

### Added

- **Gates for the two claims the project is sold on.** The benchmark job was advisory: it measured
  Mapsicle against AutoMapper, printed the ratio and exited zero regardless, which is how the
  README came to overstate it. It now fails the build when a ratio moves. A `licence-boundary` job
  fails if anything under `src/` references AutoMapper, which is RPL-1.5 or a paid licence and is
  the reason to choose Mapsicle in the first place.
- **Regression, untrusted input, fault injection and load suites.** 525 tests to 599. The
  regression suite carries one test per defect above; reverted against the pre-fix source, 19 of
  its 28 fail.
- **A documented security posture.** Over-posting works, as it does in every convention mapper. The
  README now says so, shows the DTO pattern that contains it, and `UntrustedInputTests` pins each
  statement so a change fails the build rather than making the documentation quietly wrong.
- **`Mapsicle.Validation` coverage.** Inverting every `if (source is null)` guard in that package
  used to change nothing: all thirteen tests still passed. The same mutation now fails four.
  13 tests to 27. ([#15](https://github.com/BaryoDev/Mapsicle/issues/15))
- `CLAUDE.md` and `CODEOWNERS`, neither of which the repository had.

### Behaviour changes to be aware of

- A null reference-typed source mapped to a `string` destination now yields `null` rather than
  throwing. Code relying on the exception will not see it.
- Widening numeric pairs now map. A destination that was silently left at its default will now hold
  the source value, which is the point, but it is a change in observable output.
- `MapAndValidate` and the mapper's own null handling are unchanged.

## [1.2.4] - 2026-08-19

Security release. One shipped change, deliberately: anyone taking this for the advisory
should not have to take a behaviour change with it.

### Security

- **EntityFramework**: `Microsoft.EntityFrameworkCore` moves from 8.0.0 to 8.0.30, clearing
  [GHSA-qj66-m88j-hmgj](https://github.com/advisories/GHSA-qj66-m88j-hmgj) (high) in the
  transitively resolved `Microsoft.Extensions.Caching.Memory` 8.0.0. Every install of
  `Mapsicle.EntityFramework` 1.2.3 and earlier inherited it. Staying on the 8.0 band:
  the package targets `net8.0`, and EF Core 9 is a separate decision. ([#10](https://github.com/BaryoDev/Mapsicle/issues/10))

### Changed

- `using` directives reordered by `dotnet format` in `Mapsicle.AspNetCore` and
  `Mapsicle.Caching`. No behavioural change; recorded because it is the only other
  difference in shipped source since 1.2.3.
- First release published through NuGet Trusted Publishing (OIDC), from a `v*` tag rather
  than a stored API key. ([#18](https://github.com/BaryoDev/Mapsicle/issues/18))

### Known issues, not fixed here

Verified present in this release and targeted at 1.3.0:

- Widening numeric conversions silently produce `0`: `int` to `long`, `int` to `decimal`,
  `decimal` to `double`. `int` to `int?` and `int` to `int` are unaffected, which is what
  makes it easy to miss. ([#5](https://github.com/BaryoDev/Mapsicle/issues/5))
- Mapping a null reference-typed property to a `string` destination throws
  `NullReferenceException`. ([#2](https://github.com/BaryoDev/Mapsicle/issues/2))

## [1.2.3] - 2026-07-10

### Fixed

- **Core**: `MaxDepth` circular-reference protection stayed disabled once a mapping
  delegate was cached, so mapping a cyclic object graph (e.g. EF bidirectional
  navigation properties) against a warm cache crashed the process with a
  `StackOverflowException`. Depth tracking now engages on every mapping of a type
  that can form cycles, including the collection fast paths.
- **Fluent**: `ReverseMap()` inside a `MapsicleProfile` registered a duplicate,
  unconfigured reverse map, causing `AssertConfigurationIsValid()` to fail with
  spurious "Unmapped member" errors even when the reverse side was fully configured.
- **Fluent**: the in-place `Map(source, destination)` overload now invokes
  `BeforeMap`/`AfterMap` hooks, consistent with the other `Map` overloads.
- **Core**: mapper instances created via `MapperFactory.Create()` silently dropped
  nested complex-object properties (left `null`); they now map nested objects like
  the static `Mapper`.
- **EntityFramework**: `ProjectTo<T>()` selected the `Queryable.Select` overload by
  reflection ordering; it now picks the non-indexed overload explicitly.
- **Core**: the bounded cache (`UseLruCache`) evicted in pure insertion (FIFO) order,
  so frequently-used mappers could be evicted and recompiled repeatedly; eviction now
  uses a second-chance scan that keeps recently-read entries.
- **Json**: resolved nullability warnings (CS8604) on the netstandard2.0 target.
- **Caching**: pinned `Microsoft.Extensions.Caching.Abstractions` to 8.0.0
  (8.0.1 does not exist and silently resolved to 9.0.0).

### Changed

- Package metadata is centralized in `src/Directory.Build.props`; packages now ship
  SourceLink debug info and `.snupkg` symbol packages with deterministic CI builds.
- Release builds stamp the release version into assembly metadata
  (`AssemblyVersion`/`FileVersion`), not just the NuGet package version.
- CI now runs on Windows in addition to Linux.

## [1.2.2] - 2026-07

- Improved handling of factory-created instances in `FluentMapper` and performance
  with existing objects.
- Optimized JSON mapping options initialization.
- Improved error handling in `NamingConventionExtensions`.
- Thread-safety improvements in the Serilog integration.
- Cached validator creation in validation extensions.
- Refined LRU cache eviction logic and added cache unit tests.
- Added CI workflow; updated project metadata.

## [1.2.0] and earlier

- Naming-convention and validation support.
- Dapper, DataAnnotations, Json, and Serilog integration packages and test suites.
- Initial releases of the core mapper and extension ecosystem.
