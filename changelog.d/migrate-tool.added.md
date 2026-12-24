- `Mapsicle.Migrate`, a dotnet tool with the command `mapsicle-migrate`. It replaces AutoMapper with
  the drop-in package across a folder, a solution or a project, runs the codebase's own tests before
  and after, and names every test that stopped passing. It keeps the formatting of each file it edits
  and lists each reference it refused to move with the reason.
- `mapsicle-migrate` also moves MediatR 13, MassTransit 9 and FluentAssertions 8 and later to free
  versions, and lists every line that uses EPPlus 5 and later. `docs/moving-off-paid-libraries.md` has
  the reasons and what to know first.
