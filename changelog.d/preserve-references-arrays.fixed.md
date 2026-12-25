- **`PreserveReferences` shares an array or a `HashSet<T>` with its own items.** A child whose
  `Siblings` is its parent's `Children` now holds the parent's array or set. In 2.7.0 the static
  mapper left it null and a factory mapper built another one. Two members of a factory's map that
  hold the same source list also share one array or set. An array from a source other than an array,
  `List<T>`, `HashSet<T>` or another of .NET's own mutable collections, an array or set whose item type has its own equality, and other collections built
  from their items, such as a sorted set, still behave as in 2.7.0.
