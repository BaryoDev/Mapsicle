- **`MaxObjectsPerCall` now bounds source-generated maps.** The objects and list items a generated
  pair builds cost what the runtime mapper charges for them, through `MapTo<T>(object)`, the typed
  door, the list doors and the generated extension. The extension of a pair with no collection in it
  counts nothing, because it builds a fixed number of objects. Three nested lists of 100 shared items stop at
  the limit instead of building 1,000,000 leaves. This closes the known gap in 2.7.0.
- **Rebuild every project that declares pairs with Mapsicle.SourceGen 2.7.1 and Mapsicle 2.7.1.** The
  generated code does the counting, so pairs compiled by an older generator, including those in a
  referenced library, stay uncounted until that project is rebuilt.
