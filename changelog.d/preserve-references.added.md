- **`Mapper.PreserveReferences` and `MapperOptions.PreserveReferences`, off by default.** On, one
  call builds one destination object per source instance and destination type, and a reference
  back to an instance still being mapped holds that object instead of null. 1,000 orders that
  share a customer build 1,001 objects with no null customer, nine nodes that each link the other
  eight build nine, and a source list reached twice is one destination list. The destination
  `Map(source, destination)` is handed and the list a list door builds are the copies of their
  sources, and a typed map of a derived instance is what a reference back to it gets. A destination built
  through its constructor does not exist while its arguments are mapped, so a reference back to it
  from there stays null. A destination type with value equality, such as a record, is never shared
  and maps as with the setting off, because a cycle of them makes `GetHashCode` recurse until the
  process dies. The static setting is read once when the outermost call starts, the factory's
  when the mapper is created. The fluent mapper and source-generated maps do not read it. With
  the setting on, `MaxObjectsPerCall` counts each object built, each reference to an object
  already built and each element of each collection: 1,000 orders that share a customer cost
  3,001. The result has cycles, so hashing or serializing it is the
  caller's to handle: System.Text.Json needs `ReferenceHandler.Preserve` or
  `ReferenceHandler.IgnoreCycles`, and `MapToJson` throws `JsonException` without one.
