- A list of a plain type mapped through `MapTo<T>(IEnumerable)` or `MapTo<List<T>>()` fills each
  element's public fields and getter-only collections. They came back empty, while the same
  element mapped on its own was filled.
