- **`PreserveReferences` shares an array or a `HashSet<T>` with its own items.** A child whose
  `Siblings` is its parent's `Children` now holds the parent's array or set. In 2.7.0 the static
  mapper left it null and a factory mapper built another one. An array from a source that does not
  tell its count, an array or set whose item type has its own equality, and other collections built
  from their items, such as a sorted set, still behave as in 2.7.0.
