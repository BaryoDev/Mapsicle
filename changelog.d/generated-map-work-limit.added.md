- Warning `MSG004`, reported once when the generator is newer than a Mapsicle 2.7.0 it compiles
  against and a declared pair builds more than its own object. The pairs still map, uncounted.
- `Mapsicle.GeneratedMapCount`, public because generated code calls it from your assembly. It is
  hidden from editors and not meant to be called by hand.
