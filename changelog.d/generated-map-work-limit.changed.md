- With `Mapper.PreserveReferences` on, the derived instances that one generated extension call passes
  to the core share one call when that extension counts toward `MaxObjectsPerCall`. The same instance
  reached twice is then one object, if its type can reach its own type.
