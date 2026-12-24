# Moving off .NET libraries that now charge

`mapsicle-migrate` moves a codebase off AutoMapper, and off MediatR, MassTransit, FluentAssertions
and EPPlus where the version in use charges. This page says where each one goes and why. How to run
the command is in [migrating-from-automapper.md](migrating-from-automapper.md#the-one-command).

Versions, licences and advisories below were read on 24 December 2026 from the packages on nuget.org,
their licence files, and NuGet's own vulnerability list. Check them again if you read this much later.

## You may not have to move

Each vendor still lets some people use the new versions without paying. If one of these describes
you, staying is a fair choice.

| Library | Licence of the charged versions | Who may use them free |
| :-- | :-- | :-- |
| AutoMapper 15 and later, MediatR 13 and later | RPL-1.5, or Lucky Penny Software's own licence | Code you publish under RPL-1.5. Under their Community License, organisations under five million dollars of yearly revenue that never took more than ten million in outside capital, government and higher education excluded |
| FluentAssertions 8 and later | Xceed Community License | Non-commercial use, which the licence says includes testing open-source projects. Not for a company that earns revenue |
| EPPlus 5 and later | Polyform Noncommercial 1.0.0 | Non-commercial use |
| MassTransit 9 and later | Commercial, sold by Massient | Not verified here. The package says it "must be licensed". Ask Massient about smaller companies |

A version from before the change stays free under the licence it was published with. The command
leaves such a version alone and says so.

## Where each one goes

| From | To | Licence | Code changes |
| :-- | :-- | :-- | :-- |
| MediatR 13 and later | MediatR 12.5.0 | Apache-2.0 | The statement that sets the licence key goes |
| MassTransit 9 and later, every package | MassTransit 8.5.13 | Apache-2.0 | `SetLicense` and `SetLicenseLocation` go |
| FluentAssertions 8 and later | AwesomeAssertions 8.2.0 | Apache-2.0 | `License.Accepted` goes |
| FluentAssertions.Json 8 | AwesomeAssertions.Json 8.0.0 | Apache-2.0 | None |
| EPPlus 5 and later | Refused, with every line that uses it | | See below |

NuGet lists no advisory against any version in the "To" column.

### MediatR

12.5.0 is the last release under Apache-2.0. Comparing the public members of the packages, 13.0.0
adds one property, `LicenseKey`. Going back is the smallest change there is: the same library, the
same namespaces, the same handlers.

Two things to know. 12.5.0 is from April 2025, and nobody has said it will get fixes. And version 14.3
added `OpenBehaviorClosingStrategy`. A project that uses it is refused with the place, since 12.5.0
has nothing like it.

[Mediator](https://github.com/martinothamar/Mediator) (MIT) is under active development and is a good
choice for new code. The command does not move you there. Its handlers return `ValueTask`, its
pipeline delegate takes other arguments, services are singletons unless you say otherwise, and it
does not support generic requests. Each of those can change behaviour in code that still compiles.

### MassTransit

Version 8 is Apache-2.0 and its latest release, 8.5.13, is from 13 December 2026.

It will not stay that way for long. The OpenTransit project states that MassTransit supports version 8
until the end of 2026. Moving back to 8 takes the licence question away, and leaves you on a version
that may get no more fixes.

[OpenTransit](https://github.com/OpenTransitLab/OpenTransit) is a community fork of version 8. On the
date above it had no package on nuget.org under the names we tried and no tagged release. Its own
page says it will publish after version 8 ends, for .NET 10 and later. When it ships it is the likely
next step from version 8, so going back to 8 does not close that road.

If version 9 has already written to a database, for sagas, the outbox, jobs or the SQL transport,
version 8 may not read what it wrote. Tests that start from an empty database will not show this. The
command prints a warning for each package that keeps state.

### FluentAssertions

AwesomeAssertions is a community fork that stays under Apache-2.0. The choice that matters is the
version:

- **8.2.0** still ships an assembly called `FluentAssertions.dll` with the `FluentAssertions`
  namespaces, and has every public member of FluentAssertions 8.0.0. No test file changes.
- **9.0.0 and later** renamed both to `AwesomeAssertions`. It is where new work happens. Once you are
  on 8.2.0 you can go there when it suits you, by changing the `using` lines.

Later 8.x releases of FluentAssertions added assertions that 8.2.0 does not have, such as
`HaveHost`. A project that uses one is refused with the place.

FluentAssertions 7 and earlier is Apache-2.0 and is left alone. `--all` moves version 7 to
AwesomeAssertions 7.2.1, which has the same members as FluentAssertions 7.2.2.

`FluentAssertions.Analyzers` is MIT and stays.

### EPPlus

There is no move here that keeps a workbook the same without somebody looking at it, so the command
does not write one. It lists every line that uses EPPlus and leaves the code as it was. It removes the
reference only when nothing uses it.

The free alternative is [ClosedXML](https://github.com/ClosedXML/ClosedXML) (MIT, 0.105.1). It is not
a rename. A cell takes a typed value and not any `object`, a date brings its own number format, and
charts and pivot tables have another shape or are missing. Code that writes plain tables is quick to
port by hand. Compare the files you produce, not only that the code compiles.

EPPlus 4.5.3.3 is LGPL and free, and the command leaves it alone if you are on it. We do not suggest
going back to it. It has had no release since January 2020, and on .NET Core it brings in
System.Drawing.Common 4.7.0, which has a published remote code execution advisory
(GHSA-rxg9-xrhp-64gj, fixed in 4.7.2). If you stay on it, add your own reference to a fixed version.
