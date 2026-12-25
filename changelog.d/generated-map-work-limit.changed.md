- With `Mapper.PreserveReferences` on, the derived instances that one generated extension call passes
  to the core share one call when the pair maps a collection. The same instance reached twice is then
  one object, if its type can reach its own type.
