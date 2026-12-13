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
