- `Mapsicle.Compat`, a package that runs code written against the AutoMapper 9 to 14 API on Mapsicle.
  `using AutoMapper;` keeps compiling. AutoMapper 14.0.0's own 1,356 tests pass against it. A source
  graph nested too deeply for the stack raises `MappingTooDeepException` instead of ending the
  process, within a fraction of a second also on .NET 6 and 8. It is an independent project, not
  affiliated with AutoMapper, and parts of it are adapted from AutoMapper 14.0.0 under the MIT
  licence.  `docs/compat-differences.md` lists what differs.
- `Mapsicle.Compat` contains `AutoMapper.Collection`, following its version 11.0.0, which it passes the 27
  tests of. `mapsicle-migrate` replaces a reference to that package too.
- `Mapsicle.Compat` contains `AutoMapper.Extensions.ExpressionMapping`, following its version 8.0.0, which it
  passes the 361 tests of. An expression too deep for the stack raises `MappingTooDeepException`.
  `mapsicle-migrate` replaces a reference to that package too.
- `Mapsicle.Compat` contains `AutoMapper.Extensions.EnumMapping`, following its version 4.1.0, which it passes
  the 73 tests of. `mapsicle-migrate` replaces a reference to that package too.
