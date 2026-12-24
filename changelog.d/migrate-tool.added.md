- `Mapsicle.Migrate`, a dotnet tool with the command `mapsicle-migrate`. It replaces AutoMapper with
  the drop-in package across a folder, a solution or a project, runs the codebase's own tests before
  and after, and names every test that stopped passing. A project that uses the moved code without tests
  of its own is built before and after. What goes wrong after the move is run again, and once without the
  move, so that an unsteady test or a project that only builds once is named and not put down to the move. It keeps the formatting of each file it edits,
  changes central versions where they stand, in `Directory.Packages.props` or in the `Packages.props` of the
  older `Microsoft.Build.CentralPackageVersions` SDK,
  and lists each reference it refused to move with the reason. It does not report success while a
  project still gets a replaced library from another package: it names that project and the packages
  in between, and exits with 4. A package that only the old library brought is kept where the code
  uses its types. A string that names `AutoMapper.dll` in the build output is changed to the new name,
  and so is one that names an add-on the drop-in contains, such as `Assembly.Load("AutoMapper.Collection")`.
  For `AutoMapper.Contrib.Autofac.DependencyInjection` and `AutoMapper.Collection.EntityFrameworkCore`
  the refusal links to the lines that replace them, in `docs/migrating-from-automapper.md`.
  A package whose dependencies could not be read is noted once, with the projects that use it. A feed that
  fails for a moment is asked up to three times. Code from before AutoMapper 12 that maps onto an existing
  object gets a note, because `Map(null, existing)` no longer returns null. So does code of that age that
  reads `PropertyMap.SourceMember`, which is now null for a longer path in `MapFrom`. Code from
  before 11 gets one for each `MapFrom(s => s.Active.GetValueOrDefault(true))`, which now gives false for a null.
  Code from before 12 gets one for each `context.Options.Items`, which now throws in a call without options.
- `mapsicle-migrate` also moves MediatR 13, MassTransit 9 and FluentAssertions 8 and later to free
  versions, and lists every line that uses EPPlus 5 and later. `docs/moving-off-paid-libraries.md` has
  the reasons and what to know first.
