- **`PreserveReferences` shares an array or a `HashSet<T>` with its own items.** A child whose
  `Siblings` is its parent's `Children` now holds the parent's array or set. In 2.7.0 it held null
  or one of its own, depending on the mapper and the source type. Two members of a factory's map
  that hold the same source list also share one array or set. The kinds that still behave as in
  2.7.0 are listed in the README: an array from a source whose count may be wrong, an array or set
  whose item type has its own equality, any other collection built from its items, and in the
  static mapper a source `LinkedList<T>` or LINQ query. An item that gets the shared array or set
  counts one toward `MaxObjectsPerCall`, as it does for a list, so a static map that only just
  fitted the limit can now reach it.
