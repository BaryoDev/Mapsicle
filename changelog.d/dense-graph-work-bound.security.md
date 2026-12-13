- **A call now throws `InvalidOperationException` once it has mapped `MaxObjectsPerCall` objects
  of types that can reach their own type (default 1,000,000).** 2.6.1 refuses a repeat on the
  current path, but every other path is mapped and each path is a copy, so a densely linked graph
  needs far more copies than it has objects. Twelve nodes that each link the other eleven did not
  return, and neither did a chain of 30 diamonds with no cycle at all (2^30 paths). The links are
  data, so whoever could add them decided whether the request returned. The count covers the
  outermost call and everything under it: each item of a list passed in, a list of lists included,
  each member of an object
  mapped onto an existing destination, and on `MapperFactory` maps started on other threads or
  tasks under the call. It is checked before each object is built, on `MapTo<T>(object)`,
  `MapTo<TSource, TDest>()`, the list doors, `Map(source, destination)`, `MapperFactory` and the
  fluent mapper, and a collection destination that falls back to null when its constructor throws
  does not catch it. A shared object is still copied once per path, as before. A tree or a list maps
  each object once, so a 100,000 node tree uses a tenth of the limit, but items that all point at
  one owner whose list holds them all need n(n + 1) copies: about 1,000 such items reach it.
  Raise `Mapper.MaxObjectsPerCall` or `MapperOptions.MaxObjectsPerCall` for a graph meant to be
  that large; zero or a negative value keeps the default rather than turning the limit off. A type
  that cannot reach its own type is not counted, and one that cannot reach any such type allocates
  nothing extra.
