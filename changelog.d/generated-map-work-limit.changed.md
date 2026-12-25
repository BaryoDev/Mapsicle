- With `Mapper.PreserveReferences` on, the derived instances that one generated extension call passes
  to the core share one call when that extension counts toward `MaxObjectsPerCall`. The same instance
  reached twice is then one object, if its type can reach its own type.
- Counting adds a fixed 6 to 9 ns to a call through a generated extension that counts. Next to the same
  map written by hand, a one item list goes from 1.06x to 1.22x and a 20 item list from 1.04x to 1.06x.
