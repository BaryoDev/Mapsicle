![Mapsicle](https://raw.githubusercontent.com/BaryoDev/Mapsicle/main/assets/logo-120.png)

# Mapsicle

[![CI](https://github.com/BaryoDev/Mapsicle/actions/workflows/ci.yml/badge.svg)](https://github.com/BaryoDev/Mapsicle/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Mapsicle.svg)](https://www.nuget.org/packages/Mapsicle)
[![Downloads](https://img.shields.io/nuget/dt/Mapsicle.svg)](https://www.nuget.org/packages/Mapsicle)
[![License: MIT](https://img.shields.io/badge/License-MIT-brightgreen.svg)](https://opensource.org/licenses/MIT)

[![Sponsor](https://img.shields.io/badge/Sponsor-GitHub_Sponsors-ea4aaa?logo=githubsponsors&logoColor=white)](https://github.com/sponsors/arnelirobles)

**Mapsicle** is a high-performance, modular object mapping ecosystem for .NET. Choose only what you need:

> **See it working:** [github.com/arnelirobles/mapsicle_samples](https://github.com/arnelirobles/mapsicle_samples)
> maps one e-commerce order aggregate through Mapsicle, AutoMapper and Mapperly side by side, in a
> CRUD API over SQLite, with an endpoint that reports where the three disagree. Declare a pair and
> Mapsicle matches hand written code on that graph: 287.7 ns against 288.5, allocating the same
> 1.41 KB. Mapperly and Mapster are 1.08 and 1.09.


| Package                      | Purpose                           | Dependencies      |
| :--------------------------- | :-------------------------------- | :---------------- |
| **Mapsicle**                 | Zero-config mapping               | None              |
| **Mapsicle.SourceGen**       | Compile-time mappers for declared pairs | None at runtime |
| **Mapsicle.Fluent**          | Fluent configuration + Profiles   | Mapsicle          |
| **Mapsicle.EntityFramework** | EF Core `ProjectTo<T>()`          | Mapsicle.Fluent   |
| **Mapsicle.Validation**      | FluentValidation integration      | Mapsicle.Fluent   |
| **Mapsicle.NamingConventions** | Naming convention support       | Mapsicle.Fluent   |
| **Mapsicle.Json**            | JSON serialization integration    | Mapsicle.Fluent   |
| **Mapsicle.AspNetCore**      | ASP.NET Core Minimal API helpers  | Mapsicle.Validation |
| **Mapsicle.Caching**         | Memory/Distributed cache support  | Mapsicle.Fluent   |
| **Mapsicle.Audit**           | Change tracking/diff detection    | Mapsicle.Fluent   |
| **Mapsicle.DataAnnotations** | DataAnnotations validation        | Mapsicle.Fluent   |
| **Mapsicle.Dapper**          | Dapper query-and-map helpers      | Mapsicle.Fluent   |
| **Mapsicle.Serilog**         | Mapping diagnostics via Serilog   | Mapsicle          |
| **Mapsicle.DependencyInjection** | `AddMapsicle()` with no maps to configure. The one that takes your maps is in Mapsicle.Fluent | Mapsicle      |
| **Mapsicle.Compat**         | Code written for AutoMapper 9 to 14 keeps compiling, on Mapsicle's stack guard. Independent, not affiliated with AutoMapper | Mapsicle |
| **Mapsicle.Migrate**         | `mapsicle-migrate`, a command that moves a codebase off AutoMapper and four other libraries | A tool, not a reference |

> The core `Mapsicle` package has zero dependencies. Extension packages introduce their respective third-party dependencies (listed in the table above).

Zero configuration by default. Configure only where a mapping is genuinely not conventional.

Coming from AutoMapper? [docs/migrating-from-automapper.md](docs/migrating-from-automapper.md) covers what changes, what you can delete, and where Mapsicle is the wrong answer. If you want to keep your code as it is, two lines do the move:

```bash
dotnet tool install --global Mapsicle.Migrate
mapsicle-migrate path/to/your/repository
```

They swap the package, leave `using AutoMapper;` in place, and compare your own tests before and after. Commit your work first, or add `--dry-run` to only look. See [Migration from AutoMapper](#migration-from-automapper).

---

## Why Choose Mapsicle?

> **AutoMapper 15.0 and later are no longer permissively licensed.** They are governed by
> [RPL-1.5](https://opensource.org/license/rpl-1-5/) or a licence agreement from Lucky Penny
> Software, which includes a free Community License for those who qualify. Earlier versions keep
> their original licence. RPL-1.5 is strong reciprocal: its source obligations reach software that
> is only deployed internally, not just software you distribute. Check the terms against your own
> situation rather than taking this paragraph as advice. Mapsicle is MIT, the same licence as
> Mapster and as permissive as Mapperly's Apache-2.0, so moving to it does not trade one licence
> question for another.

### When Mapsicle is the right choice, and when it is not

This section used to open by saying Mapsicle loses to a source generator on speed and always will.
That stopped being true in 2.2.0: declare a pair and it is measured at 1.00x hand written code on a
nine type aggregate, against 1.08 for Mapperly and 1.09 for Mapster. Undeclared pairs are a different
story and are still 1.80x.

Be honest about the size of that lead. Ten percent against two mappers that are also free, Mapster
under MIT and Mapperly under Apache-2.0, is a tiebreaker, not a migration. What is worth switching for is that you get it without
configuring anything, and that an undeclared pair still maps instead of failing to compile.

**Reach for Mapsicle when:**

| Situation | Why the alternatives do not fit |
| :-------- | :------------------------------ |
| Mapping a `Dictionary<string, object>` into a type | Mapperly has nothing to generate against. AutoMapper needs the pair configured. |
| A collection whose items have different runtime types | Same: nothing to generate, and the shape is only known at runtime. |
| Types arriving from plugins, reflection or configuration | Compile-time generation is not available at all. |
| Hundreds of DTOs and no appetite for a `CreateMap` per pair | Mapsicle maps by convention with no setup. AutoMapper throws when it reaches an unconfigured pair. `AssertConfigurationIsValid()` validates the maps you configured, so it does not catch a pair you never registered. |
| Object graphs that contain cycles | Mapsicle returns the default where the cycle closes, with no configuration. AutoMapper keeps the reference with no configuration, which is better if you need the cycle in the result. Mapperly needs `UseReferenceHandling` and Mapster needs `PreserveReference`; on default settings both abort the process. |
| You want to keep code written for AutoMapper 9 to 14 as it is | [One command](docs/migrating-from-automapper.md#the-one-command) swaps the package for `Mapsicle.Compat`, and `using AutoMapper;` keeps compiling. It runs AutoMapper 14's own tests in CI. The known differences are [listed](docs/compat-differences.md). |
| The licence has to be permissive | Only AutoMapper is a problem here. Mapster is MIT and Mapperly is Apache-2.0, both permissive, so this rules out one of the four rather than picking Mapsicle. |

**Reach for something else when:**

| Situation | Choose |
| :-------- | :----- |
| The compiler must prove every pair maps | **Mapperly.** A pair it cannot generate does not compile. Mapsicle warns with `MSG001` and falls back, which is safer at run time and weaker as a guarantee. |
| A rename must never silently unmap a member | **Mapperly.** Its `[MapProperty]` uses `nameof`, so a rename is a compile error. Mapsicle's `[MapFrom]` takes a string and quietly stops matching. |
| You need AOT with no path that can fall back to runtime code generation | **Mapperly.** Mapsicle's declared pairs run under NativeAOT (CI publishes a smoke binary and runs it), though the library still emits trim and AOT analysis warnings from its runtime fallback, and an undeclared pair throws `NotSupportedException` at first use, and nothing at build time stops you leaving one undeclared by accident. |
| Collection throughput at around a hundred elements bounds your workload | **Mapperly**, by about 12 percent over an undeclared Mapsicle pair on x64. A declared pair closes that. |

Mapsicle is 1.30x to 1.44x faster than AutoMapper on single objects depending on the architecture,
1.09x to 1.20x on collections, and faster again on deeply nested graphs and large collections. Against
Mapperly and Mapster the gap is ten percent either way. All of that is measured below, and all of it
is a supporting argument rather than the reason to switch.

Those figures come from the author's machines and are not what CI enforces. The `claims` job runs on a
shared x64 runner and fails if a single object is slower than 0.95x AutoMapper's time (recent runs
sit at 0.70 to 0.84), if a 100-item collection is slower than AutoMapper at all (0.78 to 0.89), or if
a declared pair is more than 1.15x hand written code. The 1.00x plus or minus 0.05 band is checked
only by `--band` on an idle machine, which no workflow runs, and the Mapperly and Mapster ratios, the
1.80x undeclared row, first-map time and the arm64 numbers are not gated.

### Quick Comparison

| Feature              | Mapsicle         | AutoMapper   | Mapperly     | Mapster      |
| :------------------- | :--------------- | :----------- | :----------- | :----------- |
| **License**          | **MIT**       | RPL-1.5, or a Lucky Penny Software agreement (a free Community License exists) | Apache-2.0 | MIT |
| **Architecture**     | Runtime + Caching, with an opt-in source generator | Runtime + Expressions | Source Generator | Runtime + Expressions, with an optional codegen tool |
| **Setup Required**   | **None**, or one line to bind the assembly at compile time | Profiles, DI | Partial class | **None** |
| **Dependencies**     | **0** (core)     | 8            | 1, attributes only | 1 (`Mapster.Core`) |
| **Deployed size**    | 59.5 KB          | 1,117.4 KB   | **29.5 KB**, attributes only | 198.0 KB |
| **Warm map, measured** | **1.00x hand written** when the pair is declared, 1.80x when it is not | 2.48x | 1.08x | 1.09x |
| **Compile-time Safety** | Partial. A pair it cannot emit warns and falls back | No | **Full. It will not compile** | Partial |
| **AOT Compatible**   | Declared pairs yes, undeclared no | No | **Yes, with no fallback to get wrong** | With its codegen tool |
| **Circular Refs**    | Terminates and returns a usable object, with no configuration. The member that would repeat an instance already being mapped is left null | **Preserves the reference by default** (measured on 15.1.3 with a plain `CreateMap`) | Default settings **overflow the stack**; correct with `UseReferenceHandling` | Default settings **overflow the stack**; correct with `PreserveReference` |
| **Memory Bounded**   | **LRU Option**   | No           | N/A          | No           |
| **Cache Statistics** | **Yes**          | No           | N/A          | No           |
| **Integrated Validation** | **Yes**     | No           | No           | No           |
| **ASP.NET Core Helpers** | **Yes**      | No           | No           | No           |

### Size

Two projects, each referencing one mapper and nothing else, `dotnet publish -c Release` on net8.0:

| | Mapsicle | AutoMapper 15.1.3 | Mapperly 4.1.1 | Mapster 7.4.0 |
| :-- | --: | --: | --: | --: |
| the mapper's own assembly | 59.5 KB | 286.0 KB | **29.5 KB**, attributes only | 166.5 KB |
| assemblies it brings with it | **0** | 8 | **0** | 1 |
| total on disk | 59.5 KB | **1,117.4 KB** | **29.5 KB** | 198.0 KB |

Mapperly wins this one, and for a real reason: the only thing it ships at runtime is the attributes
assembly, because the mapping itself is your own source. Mapsicle is second and Mapster deploys
`Mapster.Core` alongside it.

More than half of what AutoMapper 15 deploys is not mapping code. `Microsoft.IdentityModel.Tokens`,
`JsonWebTokens`, `Logging` and `Abstractions` come to 599.1 KB, and they are there because
AutoMapper 15 validates a signed licence key. Referencing it puts a JWT validation stack into your
dependency closure, larger than the mapper itself, to check that you are allowed to use the mapper.
The remaining 232.4 KB is `Microsoft.Extensions.*` for dependency injection, options and logging.

Mapsicle's core has none of that, and not by luck: the `core-has-no-dependencies` job packs
`src/Mapsicle` and fails if the nuspec declares a single dependency. Everything else in the
ecosystem is a separate opt-in package.

---

## Detailed Comparison: Mapsicle vs AutoMapper vs Mapperly vs Mapster

### Core Mapping Features

| Feature | Mapsicle | AutoMapper | Mapperly |
|---------|----------|------------|----------|
| Convention-based mapping | ✅ | ✅ | ✅ |
| Flattening (`Address.City` → `AddressCity`) | ✅ | ✅ | ✅ |
| Custom member mapping | ✅ `ForMember()` | ✅ `ForMember()` | ✅ `[MapProperty]` |
| Ignore members | ✅ `[IgnoreMap]` | ✅ `Ignore()` | ✅ `[MapperIgnore]` |
| Reverse mapping | ✅ `ReverseMap()` | ✅ `ReverseMap()` | ✅ (define both) |
| Before/After map hooks | ✅ | ✅ | ✅ |
| Type converters | ✅ `CreateConverter<>()` | ✅ `ConvertUsing()` | ✅ User methods |
| Inheritance/Polymorphism | ✅ `Include<>()` | ✅ `Include<>()` | ✅ |
| Nested object mapping | ✅ | ✅ | ✅ |
| Collection mapping | ✅ | ✅ | ✅ |
| Constructor mapping | ✅ `ConstructUsing()`, [with a difference](#api-compatibility) | ✅ `ConstructUsing()` | ✅ (automatic) |

### Configuration & Organization

| Feature | Mapsicle | AutoMapper | Mapperly |
|---------|----------|------------|----------|
| Profile support | ✅ `MapsicleProfile` | ✅ `Profile` | ❌ (partial classes) |
| Fluent configuration | ✅ | ✅ | ❌ (attributes) |
| Attribute-based config | ✅ `[MapFrom]` | ✅ | ✅ |
| Static zero-config API | ✅ `obj.MapTo<T>()` | ❌ | ❌ |
| DI-friendly | ✅ `IMapper` | ✅ `IMapper` | ✅ |
| Assembly scanning | ✅ | ✅ | N/A |

### Extension Packages

| Package/Feature | Mapsicle | AutoMapper | Mapperly |
|-----------------|----------|------------|----------|
| **EF Core ProjectTo** | ✅ `Mapsicle.EntityFramework` | ✅ Built-in | ✅ (expressions) |
| **FluentValidation** | ✅ `Mapsicle.Validation` | ❌ | ❌ |
| **DataAnnotations** | ✅ `Mapsicle.DataAnnotations` | ❌ | ❌ |
| **JSON serialization** | ✅ `Mapsicle.Json` | ❌ | ❌ |
| **ASP.NET Core** | ✅ `Mapsicle.AspNetCore` | ❌ | ❌ |
| **Caching** | ✅ `Mapsicle.Caching` | ❌ | N/A |
| **Audit/Change tracking** | ✅ `Mapsicle.Audit` | ❌ | ❌ |
| **Naming conventions** | ✅ 5 conventions | ✅ Built-in | ✅ `NamingStrategy` |

### Naming Convention Support

| Convention | Mapsicle | AutoMapper | Mapperly |
|------------|----------|------------|----------|
| PascalCase | ✅ | ✅ | ✅ |
| camelCase | ✅ | ✅ | ✅ |
| snake_case | ✅ | ✅ | ✅ |
| kebab-case | ✅ | ❌ | ❌ |
| SCREAMING_SNAKE_CASE | ✅ | ❌ | ❌ |

### Performance Characteristics

Measured rather than described. One order aggregate, nine types, three levels of nesting, two
collections, mapped on an Apple M1 under .NET 8 Release, against the same projection written out by
hand. Reproduce it from
[github.com/arnelirobles/mapsicle_samples](https://github.com/arnelirobles/mapsicle_samples).

All seven lanes in one process, each checked against the hand written baseline member by member
before a single timing is taken, because a mapper that drops a member is faster than one that does
not.

| Lane | Mean | vs hand written | Allocated |
|------|-----:|----------------:|----------:|
| hand written | 288.5 ns | 1.00 | 1.41 KB |
| **Mapsicle, pair declared** | **287.7 ns** | **1.00** | **1.41 KB** |
| Mapperly 4.1.1 | 312.8 ns | 1.08 | 1.50 KB |
| Mapster 7.4.0 | 313.7 ns | 1.09 | 1.38 KB |
| Mapsicle, declared, untyped call | 316.1 ns | 1.10 | 1.41 KB |
| Mapsicle, nothing declared | 519.5 ns | 1.80 | 1.41 KB |
| AutoMapper 15.1.3 | 715.8 ns | 2.48 | 1.48 KB |

**Read the middle of that table as a range, not a ranking.** Mapperly and Mapster are 1.08 and 1.09
here and have swapped places between runs. The three modern mappers sit inside ten percent of each
other and of hand written code, and nobody migrates a codebase for ten percent.

**What holds across every run is the two ends.** A declared pair is level with hand written code and
allocates the same. An undeclared pair is 1.80, which is still 1.4x faster than AutoMapper and needs
no setup at all.

**Mapster allocates the least of anyone**, including hand written code. Mapperly is the only lane
above the baseline, and that is one habit rather than anything structural: its collection helpers
take `IReadOnlyCollection<T>` where the member is a `List<T>`, so every `foreach` boxes the struct
enumerator. The section on
[compile-time mapping](#compile-time-mapping-and-how-it-compares-to-mapperly) shows both emitted
loops side by side.

| | Mapsicle | AutoMapper | Mapperly | Mapster |
|---|---|---|---|---|
| **First map of a pair** | 2,480 ns declared, 367,138 ns not | high, it compiles too | **none, it is already code** | it compiles at startup |
| **Startup time impact** | none for declared pairs | medium | **none** | compiles on first use or at startup |
| **AOT compatible** | declared pairs yes, undeclared no | no | **yes** | with its codegen tool |

### When to Use Each

| Scenario | Recommendation | Why |
|----------|----------------|-----|
| **Fastest warm mapping** | **Mapsicle**, pair declared | 1.00x hand written, against 1.08 and 1.09 for Mapperly and Mapster. Ten percent, which is a tiebreaker rather than a reason |
| **The compiler must prove every pair maps** | **Mapperly** | A pair it cannot generate does not compile. Mapsicle warns and falls back, which is safer at run time and weaker as a guarantee |
| **AOT, and nothing may fall back to reflection** | **Mapperly** | Mapsicle's declared pairs run under NativeAOT, but publishing reports trim and AOT analysis warnings from the runtime fallback, and an undeclared pair throws `NotSupportedException` at run time. Mapperly has no such path to leave open by accident |
| **AOT, and you will declare every pair** | **Mapsicle** or **Mapperly** | Both work. Check the build for `MSG001` if you pick Mapsicle |
| **An object graph with reference cycles** | **AutoMapper**, or **Mapsicle** | AutoMapper preserves the reference so the cycle survives intact. Mapsicle terminates and returns something usable, and leaves the member that closes the cycle null. Mapperly and Mapster both abort the process on default settings, and both are correct with one line of configuration |
| **Quick prototyping, zero setup** | **Mapsicle** or **Mapster** | Neither asks for configuration. Mapsicle additionally lets you add the generator later without touching a call site |
| **A large graph you do not want to declare** | **Mapsicle** or **Mapster** | Neither needs a line of setup. An undeclared Mapsicle pair is 1.80x hand written and still 1.4x faster than AutoMapper; Mapster is 1.09x with no declaration at all |
| **Need integrated validation** | **Mapsicle** | `Mapsicle.Validation`, no equivalent in any of the other three |
| **Existing AutoMapper codebase** | **Mapsicle.Compat**, or **AutoMapper** if licensed | [One command](docs/migrating-from-automapper.md#the-one-command) swaps the package and compares your tests before and after |
| **Budget-conscious or OSS project** | **Mapsicle**, **Mapperly** or **Mapster** | Mapsicle and Mapster are MIT, Mapperly is Apache-2.0. All three are permissive, and each asks that its licence and notices travel with the code |
| **Complex mapping configurations** | **AutoMapper** or **Mapsicle** (fluent) | |
| **ASP.NET Core Minimal APIs** | **Mapsicle** (AspNetCore package) | |
| **Need audit trail of changes** | **Mapsicle** (Audit package) | |

Two of those rows go to Mapperly on purpose. Its guarantee is stronger than Mapsicle's precisely
because it has no fallback: if it cannot emit a mapper you find out at compile time, every time.
Mapsicle trades that for a mapper that always works, and the cost of the trade is that a `MSG001` you
did not read is a pair running 1.80x instead of 1.00x.

Mapster shares several rows, and that is the honest picture rather than an oversight. It is MIT, it
maps by convention with no setup, and its configuration API is deliberately shaped like AutoMapper's
so a port is mechanical. Where Mapsicle differs is the pair of things no single competitor offers
together: no configuration to start, and hand written speed when you want it, without the call site
changing either way.

### Code Comparison

**Mapsicle (Static - Zero Config)**
```csharp
var dto = user.MapTo<UserDto>();
```

**Mapsicle (Fluent)**
```csharp
var config = new MapperConfiguration(cfg => cfg.CreateMap<User, UserDto>());
var mapper = config.CreateMapper();
var dto = mapper.Map<UserDto>(user);
```

**AutoMapper**
```csharp
var config = new MapperConfiguration(cfg => cfg.CreateMap<User, UserDto>());
var mapper = config.CreateMapper();
var dto = mapper.Map<UserDto>(user);
```

**Mapperly**
```csharp
[Mapper]
public partial class UserMapper
{
    public partial UserDto ToDto(User user);
}
// Usage
var dto = new UserMapper().ToDto(user);
```

### Unique Mapsicle Features

Features not found in AutoMapper or Mapperly:

1. **Static zero-config API**: `user.MapTo<UserDto>()` - no setup required
2. **Built-in validation integration**: Map + validate in one call with FluentValidation or DataAnnotations
3. **Audit/diff tracking**: Track what changed during mapping with `MapWithAudit<T>()`
4. **Caching integration**: Cache mapped results with `IMemoryCache`/`IDistributedCache`
5. **ASP.NET Core IResult helpers**: `MapValidateAndReturn<T, TValidator>()`
6. **JSON map-and-serialize**: `MapToJson<TDest>()`, `MapFromJson<TIntermediate, TDest>()`
7. **LRU cache option**: Memory-bounded cache for long-running applications

---

## Quick Start

### Complete Example (Copy & Paste)

```csharp
using Mapsicle;

// 1. Define your types
public class User
{
    public int Id { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string Email { get; set; }
}

public class UserDto
{
    public int Id { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
}

// 2. Map - that's it! No configuration needed
var user = new User { Id = 1, FirstName = "John", LastName = "Doe", Email = "john@example.com" };
var dto = user.MapTo<UserDto>();  // FirstName and LastName copied automatically

// 3. Map collections
List<User> users = GetUsers();
List<UserDto> dtos = users.MapTo<UserDto>();  // Entire list mapped
```

**Requirements:** .NET Standard 2.0+, .NET 8.0 or .NET 10.0 (`Mapsicle.AspNetCore` and `Mapsicle.EntityFramework` require .NET 8.0+)
**Installation:** `dotnet add package Mapsicle`

### Which Package Do I Need?

```
Do you have code written for AutoMapper that you want to keep?
└─ YES → Run: mapsicle-migrate (it swaps AutoMapper for Mapsicle.Compat)

For new code, do you need EF Core query translation (ProjectTo)?
├─ YES → Install: Mapsicle + Mapsicle.Fluent + Mapsicle.EntityFramework
└─ NO
   ├─ Do you need post-mapping validation?
   │  └─ YES → Install: Mapsicle + Mapsicle.Fluent + Mapsicle.Validation
   ├─ Do you need naming convention support (snake_case ↔ PascalCase)?
   │  └─ YES → Install: Mapsicle + Mapsicle.Fluent + Mapsicle.NamingConventions
   ├─ Do you need custom mapping logic (ForMember, hooks)?
   │  └─ YES → Install: Mapsicle + Mapsicle.Fluent
   └─ NO → Install: Mapsicle (core only - zero config)
```

| Scenario | Packages Needed |
|:---------|:----------------|
| Existing AutoMapper 9 to 14 code, kept as it is | `Mapsicle.Compat`, put in by [the command](#migration-from-automapper) |
| Simple POCO mapping | `Mapsicle` |
| API DTOs with transformations | `Mapsicle.Fluent` |
| EF Core with SQL projection | `Mapsicle.EntityFramework` |
| Map + validate DTOs | `Mapsicle.Validation` |
| snake_case ↔ PascalCase mapping | `Mapsicle.NamingConventions` |

---

## Benchmark Results

### Core Mapping Performance

BenchmarkDotNet 0.13.12, .NET 8, five warmup iterations and twenty measured, on two architectures
because one is not evidence of anything portable. Reproduce with
`dotnet run -c Release --project tests/Mapsicle.Benchmarks -- --core`, which is the job the CI gate
runs.

The arm64 figures are the **median of six runs** on an idle 4-core Ampere VM. BenchmarkDotNet's
error column describes how consistent the iterations were inside one process, which is not the same
as whether the run reproduces. On that machine it does not, closely: repeating the identical commit
moved the Mapperly collection row by 36 percent, and Mapperly is a source generator this project
has never touched. A single run of any of these rows is one sample.

**Single object, five properties:**

| Runtime | Manual  | Mapsicle    | AutoMapper | Mapperly | Mapsicle vs AutoMapper |
| :------ | ------: | ----------: | ---------: | -------: | :--------------------- |
| x64 Linux (CI runner)   | 18.6 ns | **57.8 ns** | 83.2 ns | 18.8 ns | 1.44x faster |
| arm64 Linux (Ampere VM) | 23.0 ns | **101.2 ns** | 131.3 ns | 28.2 ns | 1.30x faster |

**Mapperly is not a competitor, it is a different trade, and it wins the one this table measures.**
At 18.2 ns against hand-written code's 18.3 ns it is not close to manual, it is indistinguishable
from it, because a source generator emits ordinary C# assignments at compile time and leaves no
delegate, no cache lookup and no indirection at runtime. Mapsicle and AutoMapper both build an
expression tree, compile it, cache it, look it up and invoke through it. That apparatus is the
entire 2.5x to 3x gap, and no runtime mapper can close it, because the apparatus is what makes it
a runtime mapper.

What you buy with it: Mapperly needs a `partial class` with a `[Mapper]` attribute and a declared
method for every pair, all known at compile time. It cannot map a `Dictionary<string, object>` into
a type chosen at runtime, or a collection whose items turn out to have different runtime types,
because there is nothing for it to generate against. Mapsicle needs no configuration and resolves
types as it meets them.

**If you need the compiler to prove every mapping exists, choose Mapperly.** That guarantee is
real and Mapsicle does not offer it: a pair it cannot generate warns and falls back rather than
failing the build.

The table below measures Mapsicle's runtime engine, which is what an undeclared pair uses. Declare
the pair and it is level with hand written code instead, which is measured in
[Compile-time mapping](#compile-time-mapping-and-how-it-compares-to-mapperly) further down. Read the
undeclared row as the floor rather than the whole story.

**Other scenarios:**

| Scenario                        |    Mapsicle | AutoMapper |  Mapperly | vs AutoMapper |
| :------------------------------ | ----------: | ---------: | --------: | :------------ |
| **Flattening**, x64             |  **64.9 ns** |   101.2 ns |   21.1 ns | 1.56x faster  |
| **Flattening**, arm64           | **110.0 ns** |   140.2 ns |   33.0 ns | 1.28x faster  |
| **Collection (100)**, x64       | **2,175 ns** |  2,618 ns  |  1,933 ns | 1.20x faster  |
| **Collection (100)**, arm64     | **4,311 ns** |  4,696 ns  |  2,894 ns | 1.09x faster  |
| **Collection (10,000)**, arm64  | **481 us**   |  1,134 us  |    322 us | 2.36x faster  |
| **Deep nesting (15 levels)**, arm64 | **626 ns** | 5,145 ns  |    282 ns | 8.22x faster  |

Allocation per operation matches hand-written code for single objects and flattening (48 B and
56 B, the destination and nothing else). On a collection Mapsicle allocates 5,656 B against
AutoMapper's 6,992 B, about 19 percent less, and the same as source-generated Mapperly.

**About the collection rows.** A `List<T>` is mapped by a loop compiled for its element type, which
is where most of that number comes from. Before that loop existed these rows were 1.07x slower on
x64 and 1.04x faster on arm64, which is to say parity. Arrays, and lists whose element type is
`object`, an interface or abstract, keep the older loop and its older cost, because a loop compiled
for a type no element actually is sends every element down a slower path. If collection throughput
at this size is what your workload is bounded by, Mapperly is still faster than both, though at
2,175 ns against its 1,933 the gap on x64 is now about 12 percent.

At ten thousand the picture changes, and not because the per-element cost changed. AutoMapper
allocates 742 KB there against Mapsicle's 560 KB, enough to reach generation 2 collections while
Mapsicle stays in 0 and 1. The 2.36x is mostly that.

Three things worth more than the table:

- **The job length changes the answer.** These numbers come from five warmup iterations and twenty
  measured. The same commits under BenchmarkDotNet's ShortRun, three and three, put the arm64
  collection row at 1.05x slower rather than 1.05x faster, because three warmup iterations do not
  get compiled delegates to steady state and the mapper that compiles more pays for it. On a hosted
  runner ShortRun gave an interval of plus or minus 43 percent of the mean. The gate used to run
  that job. It does not now.
- **`Mapsicle.Fluent` is not on this table.** A complex object through the fluent configuration API
  is about 1.03x AutoMapper, and a hundred of them about 1.22x, because the fluent path maps a
  collection element by element rather than through the compiled loop. The static API is what the
  rows above measure.
- An earlier version of this table claimed 2.1x on single objects and rough parity on collections.
  Neither held when the benchmark was re-run. It went unnoticed because CI measured the comparison,
  printed it and exited zero regardless. CI now fails when the comparison changes direction, and it
  reads BenchmarkDotNet's own summary rather than a stopwatch loop, so the published numbers and
  the gated numbers come from one source.

### Edge Case Performance

| Scenario                     | Mapsicle      | AutoMapper    | Mapperly      | Notes                     |
| :--------------------------- | :------------ | :------------ | :------------ | :------------------------ |
| **Deep Nesting (15 levels)** | **626 ns**    | 5,145 ns      | 282 ns        | All safe; Mapsicle 8.22x AutoMapper |
| **Circular References**      | Handled by default, the repeat is left null | Kept by default | Opt in via `UseReferenceHandling` | AutoMapper keeps the reference, Mapsicle ends the cycle |
| **Large Collection (10K)**   | **0.48 ms**   | 1.13 ms       | 0.32 ms       | Mapsicle 2.36x AutoMapper |
| **Parallel (1000 threads)**  | ✅ Thread-safe | ✅ Thread-safe | ✅ Thread-safe | All thread-safe           |
| **Cold Start**               | Medium        | Slow          | **None**      | Mapperly pre-compiled     |

### Performance Optimizations (v1.1+)

| Optimization                       | Improvement                       | Status |
| :--------------------------------- | :-------------------------------- | :----- |
| **TypedMapperCache&lt;T,D&gt;**    | Zero-allocation generic cache     | ✅ NEW |
| **MapTo&lt;TSource,TDest&gt;()**   | Strongly-typed mapping, no boxing | ✅ NEW |
| **Skip depth tracking for simple** | No overhead for flat types        | ✅ NEW |
| **Lock-free cache reads**          | Eliminates contention             | ✅      |
| **Collection mapper caching**      | +20% for collections (v1.1)       | ✅      |
| **PropertyInfo caching**           | +15% faster cold starts           | ✅      |
| **Primitive fast path**            | Skips depth tracking              | ✅      |
| **Cached compiled actions**        | No runtime reflection             | ✅      |
| **LRU cache option**               | Memory-bounded in long-run apps   | ✅      |
| **Collection pre-allocation**      | Capacity hints for known sizes    | ✅      |

### Memory & Cache Statistics (v1.1+)

```csharp
// Enable memory-bounded caching
Mapper.UseLruCache = true;
Mapper.MaxCacheSize = 1000;  // Default

// Monitor cache performance
var stats = Mapper.CacheInfo();
Console.WriteLine($"Cache entries: {stats.Total}");
Console.WriteLine($"Hit ratio: {stats.HitRatio:P1}");  // Only when LRU enabled
Console.WriteLine($"Hits: {stats.Hits}, Misses: {stats.Misses}");
```

| Feature                  | Mapsicle (Unbounded) | Mapsicle (LRU) | AutoMapper |
| :----------------------- | :------------------- | :------------- | :--------- |
| **Memory Bounded**       | ❌                    | ✅              | ❌          |
| **Cache Statistics**     | Entry count only     | Full stats     | ❌          |
| **Configurable Limit**   | ❌                    | ✅              | ❌          |
| **Lock-Free Reads**      | ✅                    | ✅              | Partial    |

### The claims are gated

The comparison above is not only published, it is checked. `dotnet run -c Release --project
tests/Mapsicle.Benchmarks -- --quick` runs Mapsicle against AutoMapper and returns a non-zero exit
code when a ratio moves outside its bound. CI runs it on every pull request.

Two more gates guard the other half of the pitch:

- `core-has-no-dependencies` packs `Mapsicle` and fails if the nuspec declares a single dependency.
- `licence-boundary` fails if anything under `src/` references AutoMapper, which is RPL-1.5 or a
  paid licence. It is compared against in `tests/`, which is never packed.

### Run Benchmarks Yourself

```bash
cd tests/Mapsicle.Benchmarks
dotnet run -c Release              # Full suite
dotnet run -c Release -- --quick   # Smoke test
dotnet run -c Release -- --edge    # Edge cases only
```

---

## Compile-time mapping, and how it compares to Mapperly

`Mapsicle.SourceGen` generates a mapper at build time for pairs you declare. It is opt in per pair,
and everything you do not declare keeps mapping through the runtime engine exactly as before.

```csharp
[assembly: MapsicleGenerate(typeof(Order), typeof(OrderDto))]

// unchanged at the call site, now bound at compile time
var dto = order.MapTo<OrderDto>();
```

That is the whole setup. One line per pair, anywhere in the assembly.

### Or let it find them

Declaring pairs one at a time gets tedious once there are more than a handful, so there is a second
door:

```csharp
[assembly: MapsicleGenerateAll]
```

One line for the whole assembly. The generator walks your call sites for `.MapTo<TDest>()` and emits
a mapper for every pair whose source type it can read there. Nothing else changes, and the call sites
are the ones you already wrote.

It finds what the compiler can already see, which means it cannot help with the case the runtime
engine exists for:

```csharp
var dto = order.MapTo<OrderDto>();            // found: the receiver is an Order
var dto = ((object)order).MapTo<OrderDto>();  // not found: the type is not known until it runs
```

An unresolvable call site is not a gap to close. The type genuinely is not known until the call
happens, so it keeps mapping through the engine as before.

The two doors work together and a pair named both ways is emitted once. Naming a pair explicitly is
still the only way to reach one that has no call site to read: something resolved from configuration,
loaded from a plugin, or only ever mapped through `object`.

A pair scanning finds but cannot emit reports `MSG002` at information level rather than `MSG001` at
warning level. The difference is deliberate: you asked for a declared pair by name, so a silent
refusal there would be a broken promise, whereas turning one attribute on should not fill your build
log with notices about members you never mentioned.

A working repository that maps one e-commerce order aggregate through Mapsicle, AutoMapper and
Mapperly side by side, with a CRUD API over SQLite and the benchmarks below:
**[github.com/arnelirobles/mapsicle_samples](https://github.com/arnelirobles/mapsicle_samples)**

### How to actually get the fast path

Five things, and the build tells you when you have missed one.

**1. Declare the pairs that are hot.** One line each, anywhere in the assembly. You do not need to
declare everything: an undeclared pair still maps, it just pays the engine.

```csharp
[assembly: MapsicleGenerate(typeof(Order), typeof(OrderDto))]
```

**2. Declare it in the assembly that calls it.** The generated extension is `internal` to the
assembly holding the attribute, so declaring `Order` into `OrderDto` in your domain project does not
bind a call site in your API project. Put the attribute in both.

This one fails silently and only costs you part of the win. The module initializer registers the
generated delegate process-wide, so a call site in another assembly still runs generated code; it
just reaches it through the dictionary lookup instead of the compiler. That is 316.1 ns against
287.7, not the 519.5 an undeclared pair pays.

**3. Call it on a typed variable, not `object`.** The binding is the compiler choosing a more specific
extension, so it needs to see the type.

```csharp
var dto = order.MapTo<OrderDto>();              // 288 ns, bound at compile time
var dto = ((object)order).MapTo<OrderDto>();    // 310 ns, back to a dictionary lookup
```

Mapping a **collection** of a declared pair is the exception worth knowing. `orders.MapTo<OrderDto>()`
on a `List<Order>` binds to the collection overload, not to the per element extension, so it does not
get the compile-time binding. It does still run the generated mapper: the compiled list loop stands
aside for a declared pair and invokes the generated delegate per item, because inlining what the
expression builder would have produced would quietly ignore the generated mapper. That is the slower
loop and the faster mapper. Declaring the pair is still worth it; it just wins less on collections
than on single objects.

**4. Type collection members as `List<T>` or `T[]`.** The emitted loop indexes the source, which is
where most of the margin over Mapperly comes from. A member declared `IEnumerable<T>` cannot be
indexed, so the pair is refused and stays on the engine.
A destination member typed `IList<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyList<T>`,
`IReadOnlyCollection<T>` or `ImmutableList<T>` is filled from a `List<T>` or array source in both
lanes.

**5. Read the build output for `MSG001`.** That warning is the generator telling you a pair you asked
for fell back:

```
warning MSG001: Cannot generate a mapper from 'Shop.WithEnumerable' to 'Shop.WithEnumerableDto':
'Items' converts System.Collections.Generic.IEnumerable<Shop.Item> into
System.Collections.Generic.List<Shop.ItemDto>, which the engine performs and this generator
has no emitted rule for. The pair still maps through the runtime engine.
```

With `TreatWarningsAsErrors` on, `MSG001` is an error and the build fails. If you would rather keep
the fallback than fix the pair, exempt it:

```xml
<PropertyGroup>
  <WarningsNotAsErrors>$(WarningsNotAsErrors);MSG001</WarningsNotAsErrors>
</PropertyGroup>
```

Nothing is broken when you see it. It is the difference between 1.00x and 1.80x on that pair, and it
names the member responsible.

**On netstandard2.0 or .NET Framework, set the language version.** Generated code needs C# 9, and
those targets default to 7.3. Below C# 9 the generator emits nothing and reports `MSG003` once, and
every pair maps through the engine:

```xml
<PropertyGroup>
  <LangVersion>9.0</LangVersion>
</PropertyGroup>
```

With that set, a netstandard2.0 project generates like any other. The target has no
`ModuleInitializerAttribute`, so the generated file declares an internal one, unless your project
already has its own.

**To check it worked**, turn on the emitted files and read them:

```xml
<PropertyGroup>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <CompilerGeneratedFilesOutputPath>generated</CompilerGeneratedFilesOutputPath>
</PropertyGroup>

<!-- Required. The files land inside the project directory, so the SDK globs them back in as
     ordinary source and every generated type ends up defined twice. -->
<ItemGroup>
  <Compile Remove="generated/**" />
</ItemGroup>
```

A declared pair appears as a `MapTo` extension in your source type's namespace. If it is not there,
the pair was refused and `MSG001` says why.

### The numbers

`Order` into `OrderDto`: nine types, three levels of nesting, two collections, a widening, an enum
into a string, an enum into a different enum, a `DateTime` into a `DateTimeOffset` and two flattened
paths. Measured on an Apple M1, .NET 8, Release, against the same projection written out by hand,
which is the only baseline worth having.

| whole graph | mean | vs hand written | allocated |
| :---------- | ---: | --------------: | --------: |
| hand written | 288.5 ns | 1.00 | 1.41 KB |
| **Mapsicle, declared pair** | **287.7 ns** | **1.00** | **1.41 KB (1.00)** |
| Mapperly 4.1.1 | 312.8 ns | 1.08 | 1.50 KB (1.07) |
| Mapster 7.4.0 | 313.7 ns | 1.09 | 1.38 KB (0.98) |
| Mapsicle, declared, reached through an untyped call | 316.1 ns | 1.10 | 1.41 KB (1.00) |
| Mapsicle, undeclared, through the engine | 519.5 ns | 1.80 | 1.41 KB (1.00) |
| AutoMapper 15.1.3 | 715.8 ns | 2.48 | 1.48 KB (1.06) |

Generated code is level with hand written: 0.8 ns apart on a 288 ns call, well inside the run-to-run
spread, and the same 1.41 KB. Declaring the pair is what moves it from 1.80 to 1.00.

The untyped row is the same generated method reached a different way. `((object)order).MapTo<OrderDto>()`
pays a `GetType`, a dictionary probe for the delegate, a second probe to decide on depth tracking and
a cast before it runs. That 28 ns is what the compile-time binding removes.

Cold start is the larger and less obvious win:

| first map of a pair | |
| :------------------ | -----: |
| declared             | 2,480 ns |
| undeclared           | 367,138 ns |

That 148x is the `Expression.Compile` a declared pair never pays. It is what short-lived processes
hit.

It is also the mechanism behind the AOT rows above: a declared pair runs emitted C# and never reaches
`Expression.Compile`, so there is no runtime IL generation on that path. The `native-aot` CI job
publishes `tests/Mapsicle.Aot.Smoke` with NativeAOT and runs it: a declared pair maps through `MapTo`
typed and untyped, as a list and as an array.

Everything else refuses under NativeAOT with `NotSupportedException` naming the pair: an undeclared
pair, `Map` onto an existing object, `MapperFactory`, and mapping from a dictionary. Before 2.2.1 those
returned null or an empty object with no error, because the trimmer removes the metadata the runtime
builder reads. Values and strings on both sides (`5` into a `long`) still convert.

### What you write, side by side

Mapperly needs a partial class, an attribute, and a declared method per mapping, and the call site
becomes the class you declared:

```csharp
[Mapper]
public partial class OrderMapper
{
    public partial OrderDto Map(Order source);
}

var mapper = new OrderMapper();
var dto = mapper.Map(order);
```

Mapsicle needs a declaration and no call-site change:

```csharp
[assembly: MapsicleGenerate(typeof(Order), typeof(OrderDto))]

var dto = order.MapTo<OrderDto>();
var dtos = orders.MapTo<OrderDto>();
```

The difference that matters is not the line count. Mapperly's method **is** the mapping, so a pair it
cannot generate does not exist and code calling it does not compile. Mapsicle's declaration is a
request: a refused pair reports `MSG001` and still maps through the engine, and a type you never
declared still maps with no declaration at all.

|  | setup | a pair you forget | a member it cannot emit |
| :--- | :--- | :--- | :--- |
| **Mapsicle** | none, or one line to bind it | nothing to forget | `MSG001` warning, engine handles it, build continues unless warnings are errors |
| **Mapperly** | a partial method per mapping | `RMG020` warning | compile error |
| **AutoMapper** | a `CreateMap` per pair in the graph | member is silently empty at run time | silently empty |

### What comes out, side by side

Both emit a method per type with direct calls, and they are nearly identical. The divergence is the
collection loop, and it is the whole of the 12 percent above.

Mapperly widens the parameter to an interface:

```csharp
private List<OrderLineDto> MapToListOfOrderLineDto(
    IReadOnlyCollection<OrderLine> source)      // widened from List<T>
{
    var target = new List<OrderLineDto>(source.Count);
    foreach (var item in source)                // boxes List<T>'s struct enumerator
        target.Add(MapToOrderLineDto(item));
    return target;
}
```

Mapsicle keeps the concrete type and indexes it:

```csharp
internal static List<OrderLineDto> P0_List4(List<OrderLine>? source)
{
    if (source is null) return new List<OrderLineDto>();

    var target = new List<OrderLineDto>(source.Count);
    for (var i = 0; i < source.Count; i++)
    {
        var item = source[i];
        target.Add(P0_Object5(item)!);
    }
    return target;
}
```

`foreach` over `IReadOnlyCollection<T>` calls `IEnumerable<T>.GetEnumerator()`, which boxes
`List<T>`'s struct enumerator on the heap and then dispatches every `MoveNext` and `Current` through
an interface. Measured in isolation on four collections holding five items, that costs **38.5 ns and
120 bytes** against the indexed form. The whole-graph gap between Mapperly and hand written is 33.4 ns
and about 90 bytes. It is the same thing, and it is the only column where Mapperly sits above the
baseline.

None of that is a criticism of Mapperly, which is an excellent library and was 12 percent from the
speed limit before anyone went looking for the reason.

### Where the two behave differently

|  | Mapsicle | Mapperly 4.1.1 |
| :--- | :--- | :--- |
| enum into a different enum | matched by **name** | matched by **value**, and will return a number the destination declares no member for |
| a reference cycle | engine stops where an instance repeats and returns | follows it until the stack ends, aborting the process |
| a pair it cannot handle | maps through the engine | does not exist |
| a source member nothing maps | silent | `RMG020` |

### What the generator emits

Numeric widening, enum into a string, enum into a different enum by name, `DateTime` into
`DateTimeOffset`, nullable lifting, nested objects, `List<T>` and array collections, and flattened
paths up to four levels deep.

A generated mapper is planned from the declared types. Where the source, a member or a collection
element is declared as a type that can be derived from and holds an instance of a derived type, that
one instance goes to the engine, which maps by the runtime type as it does without the generator. A
sealed type has no such check. Under NativeAOT the engine cannot build a pair at run time, so declare
the derived pair as well, or the call throws `NotSupportedException` naming it.

These are refused on purpose, and each is a refusal rather than a gap. A refused pair reports
`MSG001`, keeps mapping through the engine, and the call site does not change:

- **A cyclic graph.** Generated code has no cycle check and the engine has one, so emitting a mapper
  that follows a cycle would produce a lane that aborts the process where the other returns.
- **A destination member with a non-public setter.** Reflection can write one and generated code
  cannot, so emitting the pair would silently return less than the engine does.
- **Anything into a string that is not an enum.** The engine formats through
  `CultureInfo.InvariantCulture`, and re-deriving that in the emitter is how two implementations of
  one rule start disagreeing.
- **A public field on either side, or a getter-only collection.** The engine copies fields and fills
  setterless collections in place; generated code can do neither, so emitting the pair would return
  less than the engine does.
- **A `required` destination member nothing maps to.** Reflection may leave one unset and an object
  initializer may not, so emitting it would fail your build inside a file you cannot edit.
- **A source or destination the emitter cannot express**: a cyclic graph, a generic type, a
  non-public type, or a destination with no public parameterless constructor.

Two things to know before using it on your own code. The generated extension is **internal to the
assembly that declares the pair**, so declaring it in one project does nothing for another. And if
you turn on `EmitCompilerGeneratedFiles`, exclude the output folder from compilation: it lands inside
the project directory, the SDK globs it back in, and every generated type is defined twice.

### Why both lanes are proven to agree

The generator is a second implementation of the conversion rules, which is the one thing
[CONTRIBUTING.md](CONTRIBUTING.md) says must exist once. That exception is paid for with a
conformance suite: one table of cases run through the runtime engine and the generated code,
asserting identical output member by member.

It also asserts every declared pair was actually generated, which is the assertion the suite is worth
having for. A refused pair falls back to the runtime engine, which is the lane the comparison uses,
so both sides agree and every test passes. Making the generator's name matching case sensitive, so it
matched nothing, left the entire suite green until that check existed. The same trap caught widening,
nesting, collections and flattening: all four had passing tests before any of them was emitted.

The band is gated too, by two instruments:

```bash
dotnet run -c Release --project tests/Mapsicle.Benchmarks -- --band
```

CI checks allocation exactly, because generated code allocating more than hand written is how the
collection regression shows up and bytes are deterministic where a shared runner's clock is not.
Reintroducing the interface loop above fails it with the cause named. The 1.00 plus or minus 0.05
band is checked under `--band` on an idle machine, because the `claims` job runs on `ubuntu-latest`
where this repository has measured a 99.9 percent interval of plus or minus 43 percent of the mean,
and a five percent bound on a forty percent instrument fails for reasons that have nothing to do with
the emitter.

---

## Installation

```bash
# Core package - zero config
dotnet add package Mapsicle

# Fluent configuration + Profiles (optional)
dotnet add package Mapsicle.Fluent

# EF Core ProjectTo (optional)
dotnet add package Mapsicle.EntityFramework

# FluentValidation integration (optional)
dotnet add package Mapsicle.Validation

# Naming conventions support (optional)
dotnet add package Mapsicle.NamingConventions

# Serilog structured logging (optional)
dotnet add package Mapsicle.Serilog

# Dapper integration (optional)
dotnet add package Mapsicle.Dapper

# JSON serialization (optional)
dotnet add package Mapsicle.Json

# ASP.NET Core Minimal API helpers (optional)
dotnet add package Mapsicle.AspNetCore

# Memory/Distributed caching (optional)
dotnet add package Mapsicle.Caching

# Change tracking/audit (optional)
dotnet add package Mapsicle.Audit

# DataAnnotations validation (optional)
dotnet add package Mapsicle.DataAnnotations

# Dependency injection: AddMapsicle(), no configuration (optional)
dotnet add package Mapsicle.DependencyInjection

# Compile-time mappers for pairs you declare (optional, analyzer only)
dotnet add package Mapsicle.SourceGen

# Keep code written for AutoMapper 9 to 14, change only the package (optional)
dotnet add package Mapsicle.Compat

# The command that moves a codebase off AutoMapper (a tool, nothing references it)
dotnet tool install --global Mapsicle.Migrate
```

---

## Package 1: Mapsicle (Core)

### Basic Mapping
```csharp
using Mapsicle;

var dto = user.MapTo<UserDto>();              // Single object
List<UserDto> dtos = users.MapTo<UserDto>();  // Collection
var flat = order.MapTo<OrderFlatDto>();       // Auto-flattening
```

### Attributes
```csharp
public class UserDto
{
    [MapFrom("UserName")]  // Map from different property
    public string Name { get; set; }

    [IgnoreMap]             // Never mapped
    public string Secret { get; set; }
}
```

### Stability Features
```csharp
// A cycle ends where an instance repeats. A graph too deep for the stack throws
Mapper.MaxDepth = 32;  // Default. Deeper graphs still map whole

// Validation at startup
Mapper.AssertMappingValid<User, UserDto>();

// Logging
Mapper.Logger = Console.WriteLine;

// Memory-bounded caching (prevents memory leaks in long-running apps)
Mapper.UseLruCache = true;   // Enable LRU cache
Mapper.MaxCacheSize = 1000;  // Limit cache entries

// Cache statistics
var stats = Mapper.CacheInfo();
Console.WriteLine($"Hit ratio: {stats.HitRatio:P1}");

// Scoped instances with isolated caches
using var mapper = MapperFactory.Create();
var dto = mapper.MapTo<UserDto>(user);  // Uses isolated cache
```

### Densely linked graphs and `PreserveReferences`

Default results are unchanged from 2.6.1: a reference back to an instance still being mapped is
null, and an instance reached by two paths is copied once per path.

`MaxObjectsPerCall` is new. One call throws `InvalidOperationException` once it has done
1,000,000 units of work. Each of these counts one unit, for every type, not only types that can
reach themselves:

- each destination object the runtime mapper builds, wherever it sits. A pair declared for the
  source generator is counted only in part, see below;
- each element of a collection the mapper builds element by element that has no object built for
  it: a null, a converted scalar, a refused repeat, or an item handed back as it is, such as a
  cache hit. This covers a list, array, set or other collection rebuilt from converted or mapped
  elements, a dictionary, a collection member of an existing destination filled in place, and the
  list a list door returns. An element whose object is built costs that object and nothing more.
  The items of a list or lazy sequence passed to a list door count as they are read, on every
  door: `MapTo`, `MapperFactory`, the fluent mapper and the collection helpers of the add-on
  packages;
- with `PreserveReferences` on, each reference to an object already built.

A collection member whose source can be assigned to the destination as it is, such as a
`List<int>` into a `List<int>` or an `int[]` into an `int[]`, is handed over whole and costs
nothing, and so is the copy of an already counted list into an array or a set. The plain root
that a single map is handed costs nothing either.

So a linear map over a million objects now throws by default. A list of 1,000,000 plain items
maps, and one more throws. An order with five lines costs 6, so 200,000 such orders cost
1,200,000 and about 166,000 fit. A DTO holding a converted list of more than a million scalars, a
`List<int>` into a `List<long>`, throws too, each scalar costing one. The ways out are to raise
`Mapper.MaxObjectsPerCall`, or `MapperOptions.MaxObjectsPerCall` for a `MapperFactory` mapper,
or to turn on `PreserveReferences` where the graph shares instances. A 100,000 node tree costs
100,000, a tenth of the limit, and 20,000 orders with a customer and four lines each cost 120,000.
Items that all point at one owner whose list holds them all need n(n + 1) copies, so about 1,000
such items reach it.

**The limit does not bound a source-generated map.** Reached through `MapTo<T>(object)`, the typed
door or a list door, a declared pair costs one unit for its own object, and the objects and list
items the generated code builds inside it cost nothing. The generated extension, which an
exact-type `order.MapTo<OrderDto>()` binds to, costs nothing at all. So a declared pair whose
members share instances can still build far more objects than the limit: three nested lists of 100
shared items build 1,000,000 leaves at a limit of 1,000. This is how 2.6.1 behaved for every pair.
Until generated code counts, planned for 2.7.1, do not declare a pair whose source graph an
outside caller can shape. Left undeclared, the runtime mapper maps it and the limit holds.

```csharp
Mapper.MaxObjectsPerCall = 5_000_000;  // raise the limit
Mapper.PreserveReferences = true;      // or build each shared instance once

var mapper = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = 5_000_000 });
var sharing = MapperFactory.Create(new MapperOptions { PreserveReferences = true });
```

`PreserveReferences` is off by default. On, one call builds one destination object per source
instance and destination type, for a type that can reach its own type:

- A reference back to an instance still being mapped holds its object, so `order.Customer.Orders`
  contains `order`. 1,000 orders that share a customer build 1,001 objects with no null customer.
- Such an instance reached by two paths is one object, and a list of them reached twice is one
  destination list. An instance of a type that cannot reach its own type, such as a leaf holding
  only scalars, is copied on each path, as with the setting off.
- A destination built through its constructor does not exist while its arguments are mapped, so a
  reference back to it from there is null, and an object that leads to that null is not handed to
  a later reference.
- A destination type with value equality, such as a record or a class that overrides `Equals` or
  `GetHashCode`, is never shared and maps as it does with the setting off. A cycle of such objects
  makes `GetHashCode` recurse until the process dies, for example when a `HashSet<T>` is filled.
- The limit also counts each reference to an object already built. 1,000 orders that share a
  customer cost 2,001: 1,001 objects and 1,000 references to ones already built.
- `Mapper.PreserveReferences` is read once when the outermost call starts, and
  `MapperOptions.PreserveReferences` when the mapper is created.
- The fluent mapper and source-generated maps do not read it. A derived instance that a generated
  map passes to the core is mapped by the core, which does.

The result has cycles. Hashing, comparing or serializing it is the caller's to handle:
System.Text.Json needs `ReferenceHandler.Preserve` or `ReferenceHandler.IgnoreCycles`. So does
`MapToJson` from Mapsicle.Json: on a result with a cycle it throws `JsonException` unless the
options passed to it set one of them.

`MapAndValidateAllAsync` and `MapCollectionToCachedAsync` await each item in turn, and a call's
count stays on its thread, so each item is a call with a count of its own: 20 items can build 20
times the limit. Their synchronous forms hold one count for all items.

---

## Package 2: Mapsicle.Fluent

### Basic Configuration
```csharp
using Mapsicle.Fluent;

var config = new MapperConfiguration(cfg =>
{
    cfg.CreateMap<User, UserDto>()
        .ForMember(d => d.FullName, opt => opt.MapFrom(s => $"{s.First} {s.Last}"))
        .ForMember(d => d.Password, opt => opt.Ignore())
        .ForMember(d => d.Status, opt => opt.Condition(s => s.IsActive));
});

config.AssertConfigurationIsValid();
var mapper = config.CreateMapper();
```

### Nested pairs

A configured pair maps through its configuration wherever it sits in the graph, not only when it
is the pair handed to `Map`:

```csharp
var config = new MapperConfiguration(cfg =>
    cfg.CreateMap<User, UserDto>().ForMember(d => d.Password, opt => opt.Ignore()));

var order = config.CreateMapper().Map<OrderDto>(new Order { Customer = user, Watchers = { user } });
// order.Customer.Password and order.Watchers[0].Password are both null
```

That holds for a member, for an element of a `List<T>`, an array, a `HashSet<T>` or a collection
interface, for a dictionary value, for a collection with no setter, at any depth, and through a
parent pair that has no `CreateMap` of its own. `Ignore`, `MapFrom`, `ResolveUsing`, `Condition`,
`BeforeMap`, `AfterMap`, `ConstructUsing`, `Include`, `ReverseMap` and `CreateConverter` all apply.
The destination of the pair can be a class, a record, a struct or a record struct.

The instance decides which pair applies, not the type it is declared as. A member declared as a
base type goes through the pair for the instance it holds. So does the source of
`Map<TSource, TDest>(source)` and of `Map(source, destination)` when `TSource` is a base class, an
interface or `object`, the same as `Map<TDest>(object)`. `Map(source, destination)` also chooses
the pair by the type of the destination object handed in, not by `TDest`. The members it writes
are still those of `TDest`, or of the pair's destination type when the pair is registered for a
type below `TDest`. The mapper registered by `AddMapsicle` behaves the same way.

When more than one pair fits an instance, the nearest one applies, on every entry point and for a
nested member alike. The order of the `CreateMap` lines does not matter.

1. The pair registered for the instance's own type.
2. Otherwise the pair for the nearest type above it. A base class is as far as the steps up to it.
   An interface is as far as the class that brought it in, so a pair for `IUser`, implemented by
   `User`, applies to an `Admin` before a pair for `Person` does. Of two interfaces at the same
   distance, the one that extends the other applies.
3. When a pair for a class and a pair for an interface are equally near, the one registered for
   the type the caller named applies: `TSource`, or the declared type of the member, of the
   collection's elements or of the dictionary's values. A collection's own element type comes
   first, so a `List<Member>` in a member declared `IEnumerable<IMember>` goes by `Member`. What
   the holder declares is used when no tied pair is registered for that type, and one level deep
   only: a `List<List<Owner>>` held as an `IEnumerable<IEnumerable<Member>>` is not settled by it.
4. When that does not settle it, the map throws an `InvalidOperationException` that names the
   pairs. This is found the first time such an instance is mapped, not when the configuration is
   built. A `CreateMap` for the instance's own type settles it.

Of two pairs registered for the same source type, one for the destination type that was asked
for applies before one reached through `Include`. An included pair whose source type is nearer
the instance applies first. Up to 2.5.0 `Map<TDest>(object)` took the first registered pair that
fit, so swapping two `CreateMap` lines could change which configuration a derived instance got.

A pair registered for a base class or an interface reads the members of that type and no others.
`CreateMap<Person, PersonDto>()` applied to a `User` copies what a `Person` has and leaves
`User.Password` out, and a pair on an interface reads the interface's own members, including ones
the instance implements explicitly. Members an interface inherits from another interface are not
read. Configured pairs nested under those members still apply. An instance that no pair fits is
mapped by convention from its own type, as `MapTo<T>()` maps it.

Up to 2.5.0 only the top-level pair and the elements of a top-level collection used the
configuration, and a nested pair was mapped by convention. If an application has a `CreateMap`
for a pair that also appears as a member of another mapped type, its output for that member
changes: what the configuration says now happens there too.

A map from a type to itself, such as `CreateMap<User, User>()`, makes a copy. A member of that
type gets its own instance in the destination, mapped through the pair. Within one `Map` call each
source instance is copied once: two members that held the same object hold the same copy, and a
child that points back at its parent points at the copy of the parent. Two members whose declared
types pick different pairs for that object (rule 3 above) each get the copy their pair makes.

What is not covered:

- Any destination collection other than `List<T>`, an array, `HashSet<T>`, a collection interface
  or `Dictionary<,>` is left to the core mapper, at the top level and nested alike, so its
  elements are mapped by convention and the element pair's configuration is skipped. That includes
  `Queue<T>`, `Stack<T>`, `LinkedList<T>`, `ObservableCollection<T>`, `SortedSet<T>`,
  `ConcurrentBag<T>` and `ConcurrentQueue<T>`.
- A member that reaches its destination only through a constructor parameter, with no setter, is
  built by the core mapper. A positional record is not this case: its members have `init` setters.
- A member whose type is the same on both sides is handed over by reference unless a pair in the
  configuration applies to the instance it holds. A list, array, set or dictionary whose type is
  the same on both sides is handed over as it is unless a pair in the configuration can apply to
  an element, a pair from a derived type or an interface included. When one can, the collection
  is rebuilt: each element a pair applies to is mapped through it and every other element is the
  same instance. A rebuilt `HashSet` or `Dictionary` keeps the source's comparer. A dictionary
  key goes through the pair that applies to it as a value does, and two source keys that map to
  one destination key throw `InvalidOperationException`. Only a `List<T>`, an array, a
  `HashSet<T>` or a `Dictionary<TKey, TValue>` is rebuilt, and only when the member holds exactly
  that type. A list interface member (`IList<T>`, `IEnumerable<T>` and the like) is rebuilt when it
  holds a `List<T>` and handed over whole when it holds an array. Every other collection is still handed over whole, with the pair not applied to its
  elements: `Stack<T>`, `Queue<T>`, `LinkedList<T>`, `Collection<T>`, `ReadOnlyCollection<T>`,
  `ObservableCollection<T>`, `SortedSet<T>`, `SortedDictionary<TKey, TValue>`,
  `ConcurrentDictionary<TKey, TValue>`, `ReadOnlyDictionary<TKey, TValue>`, the immutable
  collections, a subclass of `List<T>`, a collection nested in another (`List<List<T>>`,
  `Dictionary<TKey, List<T>>`, `T[][]`), and an element or key declared `object`. A public field
  and a flattened member are always handed over by reference.
- A destination declared as a nullable struct stays null even when a pair onto the struct is
  configured: a `UserDto?` member, a `List<UserDto?>` and `Map<UserDto?>(user)`, where `UserDto`
  is a struct. Nothing is copied into it. Declare it as the struct.
- A cycle through a pair whose destination is a struct stops like any other
  cycle, and the element where it stops is a struct with every member at its default, because a
  struct cannot be null.
- A pair whose destination is a struct is built by the core mapper before its hooks run. `BeforeMap`
  runs after the source's members have been read, and the source getter of a member the pair
  ignores is still called. The same holds for a class with no parameterless constructor, a
  positional record included. A pair whose destination is a class with a parameterless
  constructor runs `BeforeMap` first and does not read an ignored member.
- A nested member the core mapper has no rule for is left as it was, even when the configuration
  could map it: a member declared as an interface whose pair has a `ConstructUsing`, and a
  `List<string>` into a `List<Guid>` with a `CreateConverter<string, Guid>`. `Map<IUserView>(user)`
  and `Map<List<Guid>>(list)` at the top level apply both.
- A member of a value type goes through the converter registered for its declared type. A `Coin?`
  member that holds a value uses a `CreateConverter<Coin?, View>`, where `Map<Coin?, View>(coin)`
  unwraps the value and applies a pair for `Coin`. A member that is null stays null, and no
  converter is called for it.
- A hook that runs in the map of one instance and maps another instance onto an existing
  destination loses the copy of that other instance when the map the hook runs in then fails. A
  later reference to it in the same call gets a new copy. When the map that fails is the map of
  the instance itself, the destination it was mapped onto stays its copy.
- A destination handed in as `object`, `Map<TSource, object>(source, destination)`, is kept as the
  copy under `object`. A member that points back at the source gets a second copy and not the
  destination. Name the destination type.

A nested member that holds another runtime type than on the call before allocates 32 B to remember
the plan for the new type. One that keeps holding the same type allocates nothing for it.

### DI Integration
```csharp
// In Program.cs
services.AddMapsicle(cfg =>
{
    cfg.CreateMap<User, UserDto>();
}, validateConfiguration: true);

// In your service
public class UserService(IMapper mapper)
{
    public UserDto GetUser(User user) => mapper.Map<UserDto>(user);
}
```

### Lifecycle Hooks
```csharp
cfg.CreateMap<Order, OrderDto>()
    .BeforeMap((src, dest) => dest.CreatedAt = DateTime.UtcNow)
    .AfterMap((src, dest) => dest.WasProcessed = true);
```

### Polymorphic Mapping
```csharp
cfg.CreateMap<Vehicle, VehicleDto>()
    .Include<Car, CarDto>()
    .Include<Truck, TruckDto>();
```

### Custom Construction
```csharp
cfg.CreateMap<Order, OrderDto>()
    .ConstructUsing(src => OrderFactory.Create(src.Type));
```

### Global Type Converters
```csharp
cfg.CreateConverter<Money, decimal>(m => m.Amount);
cfg.CreateConverter<Money, string>(m => $"{m.Currency} {m.Amount}");
```

---

## Package 3: Mapsicle.EntityFramework

**`ProjectTo<T>()`** that translates to SQL, no in-memory loading.

```csharp
using Mapsicle.EntityFramework;

var dtos = await _context.Users
    .Where(u => u.IsActive)
    .ProjectTo<UserEntity, UserDto>()
    .ToListAsync();

// Flattening in SQL: Customer.Name → CustomerName
var orders = _context.Orders
    .ProjectTo<OrderEntity, OrderFlatDto>()
    .ToList();
```

### ProjectTo with Fluent Configuration
```csharp
// ForMember expressions are translated to SQL!
var config = new MapperConfiguration(cfg =>
{
    cfg.CreateMap<Order, OrderDto>()
        .ForMember(d => d.CustomerName, opt => opt.MapFrom(s => s.Customer.FirstName + " " + s.Customer.LastName))
        .ForMember(d => d.Total, opt => opt.MapFrom(s => s.Lines.Sum(l => l.Quantity * l.UnitPrice)));
});

// These expressions translate to SQL queries
var orders = _context.Orders.ProjectTo<Order, OrderDto>(config).ToList();
```

`Ignore` and `MapFrom` apply at every level of the projection. A member configured with
`ResolveUsing` or `Condition` is left out of it and keeps the value the destination type gives it,
because both are delegates and a query cannot carry one. `Mapper.Logger` names each member left out.
`Map` on the same configuration runs the resolver and asks the condition.

Not covered: a nested member or a list whose type is the same on both sides is projected as it
is, so a pair onto that same type (`CreateMap<Customer, Customer>()` with an `Ignore`) is not
applied to it. Give the projection a destination type of its own for such a member.

---

## Package 4: Mapsicle.Validation

**Post-mapping validation** using FluentValidation, validate DTOs immediately after mapping.

### Basic Usage

```csharp
using FluentValidation;
using Mapsicle.Fluent;
using Mapsicle.Validation;

// 1. Define your validator
public class UserDtoValidator : AbstractValidator<UserDto>
{
    public UserDtoValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Name is required");
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Age).GreaterThan(0).WithMessage("Age must be positive");
    }
}

// 2. Map and validate in one call
var result = mapper.MapAndValidate<User, UserDto, UserDtoValidator>(user);

if (result.IsValid)
{
    return Ok(result.Value);  // The mapped DTO
}
else
{
    return BadRequest(result.ErrorsByProperty);  // { "Email": ["Valid email is required"] }
}
```

### API Overview

```csharp
// Map and validate with validator type
var result = mapper.MapAndValidate<TSource, TDest, TValidator>(source);

// Map and validate with validator instance
var validator = new UserDtoValidator();
var result = mapper.MapAndValidate<UserDto>(source, validator);

// Validate an existing object
var result = dto.Validate<UserDto, UserDtoValidator>();

// Get value or throw exception
var dto = result.GetValueOrThrow();  // Throws ValidationException if invalid
```

### Result Properties

```csharp
result.IsValid           // bool - true if validation passed
result.Value             // TDest - the mapped object
result.Errors            // IList<ValidationFailure> - all validation errors
result.ErrorsByProperty  // IDictionary<string, string[]> - errors grouped by property
result.ValidationResult  // FluentValidation.Results.ValidationResult - full result
```

### Real-World Example: API Controller

```csharp
[ApiController]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private readonly IMapper _mapper;
    private readonly IUserRepository _repo;

    public UsersController(IMapper mapper, IUserRepository repo)
    {
        _mapper = mapper;
        _repo = repo;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest request)
    {
        var result = _mapper.MapAndValidate<CreateUserRequest, UserDto, UserDtoValidator>(request);

        if (!result.IsValid)
        {
            return BadRequest(new { errors = result.ErrorsByProperty });
        }

        var user = await _repo.CreateAsync(result.Value);
        return CreatedAtAction(nameof(GetById), new { id = user.Id }, user);
    }
}
```

---

## Package 5: Mapsicle.NamingConventions

**Automatic naming convention conversion**, map between `snake_case`, `PascalCase`, `camelCase`, and `kebab-case`!

### Basic Usage

```csharp
using Mapsicle.NamingConventions;

// Source uses snake_case (e.g., from Python API or database)
public class ApiResponse
{
    public int user_id { get; set; }
    public string first_name { get; set; }
    public string email_address { get; set; }
}

// Destination uses PascalCase (C# convention)
public class UserDto
{
    public int UserId { get; set; }
    public string FirstName { get; set; }
    public string EmailAddress { get; set; }
}

// Map with naming convention conversion
var dto = apiResponse.MapWithConvention<ApiResponse, UserDto>(
    NamingConvention.SnakeCase,
    NamingConvention.PascalCase);

// dto.UserId == apiResponse.user_id
// dto.FirstName == apiResponse.first_name
```

### Built-in Conventions

| Convention | Example | C# Property |
|:-----------|:--------|:------------|
| `NamingConvention.PascalCase` | `UserName` | Standard C# |
| `NamingConvention.CamelCase` | `userName` | JavaScript/JSON |
| `NamingConvention.SnakeCase` | `user_name` | Python/Ruby/SQL |
| `NamingConvention.KebabCase` | `user-name` | URLs/CSS |

### Convert Property Names

```csharp
// Convert a single name
var snake = "UserName".ConvertName(NamingConvention.PascalCase, NamingConvention.SnakeCase);
// Result: "user_name"

var pascal = "first_name".ConvertName(NamingConvention.SnakeCase, NamingConvention.PascalCase);
// Result: "FirstName"

var camel = "OrderCount".ConvertName(NamingConvention.PascalCase, NamingConvention.CamelCase);
// Result: "orderCount"
```

### Use with Fluent Mapper

```csharp
// Combine with IMapper for convention-based mapping
var dto = mapper.MapWithConvention<ApiResponse, UserDto>(
    apiResponse,
    NamingConvention.SnakeCase,
    NamingConvention.PascalCase);
```

The convention pass skips a member the mapper binds, or the configuration ignores or resolves with
`MapFrom`. Any other member is filled while it still holds the value a new `UserDto` starts with, so
what an `AfterMap` set is kept. A member initialised to a new instance, such as `Tags = new()`, is
always filled, because every destination starts with a different instance.

### Check Name Matching

```csharp
// Check if names match across conventions
bool match = NamingConvention.NamesMatch(
    "user_name", NamingConvention.SnakeCase,
    "UserName", NamingConvention.PascalCase);
// Result: true
```

Matching compares the letters and digits and ignores case and where the words break, so `user_id`
matches `UserID` and `address_line_1` matches `AddressLine1`. When a name is converted, an acronym
stays one word: `HTTPServerID` becomes `http_server_id`.

### Real-World Example: External API Integration

```csharp
public class ExternalApiClient
{
    private readonly HttpClient _http;

    public async Task<UserDto> GetUserAsync(int id)
    {
        // External API returns snake_case JSON
        var response = await _http.GetFromJsonAsync<ExternalUserResponse>($"/users/{id}");

        // Convert to C# conventions
        return response.MapWithConvention<ExternalUserResponse, UserDto>(
            NamingConvention.SnakeCase,
            NamingConvention.PascalCase);
    }
}

// External API response (snake_case)
public class ExternalUserResponse
{
    public int user_id { get; set; }
    public string first_name { get; set; }
    public string last_name { get; set; }
    public string email_address { get; set; }
    public DateTime created_at { get; set; }
}

// Internal DTO (PascalCase)
public class UserDto
{
    public int UserId { get; set; }
    public string FirstName { get; set; }
    public string LastName { get; set; }
    public string EmailAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}
```

---

## Package 6: Mapsicle.Serilog

**Structured logging** for mapping calls, with timing and an optional slow-mapping warning.

### Basic Setup

```csharp
using Mapsicle.Serilog;
using Serilog;

var logger = new LoggerConfiguration()
    .WriteTo.Console()
    .MinimumLevel.Debug()
    .CreateLogger();

// Global: every MapWithLogging call writes to this logger
SerilogExtensions.UseSerilog(logger);
```

`UseSerilog` also sets `Mapper.Logger`, so the core's own diagnostics (depth limits, cycles) go to
the same logger at Information level.

### Map with Logging

```csharp
var dto = user.MapWithLogging<UserDto>();
// [Mapsicle] Mapped {SourceType} -> {DestType} in {ElapsedMs:F2}ms (cached: {IsCached})

var dtos = users.MapCollectionWithLogging<UserDto>();
// [Mapsicle] Mapped collection of {Count} items to {DestType} in {ElapsedMs:F2}ms
```

The logger comes from `UseSerilog`, not from the call. A mapping that throws is logged at Error and
rethrown.

### Slow Mapping Warnings

Off by default. Turn it on when you call `UseSerilog`:

```csharp
SerilogExtensions.UseSerilog(logger, options =>
{
    options.SlowMappingThreshold = TimeSpan.FromMilliseconds(50);
});

var dto = largeObject.MapWithLogging<LargeDto>();
// Over 50 ms, also logs at Warning: [Mapsicle] Slow mapping detected: ...
```

### Scoped Logging for Batch Operations

```csharp
using (var scope = SerilogExtensions.BeginMappingScope("OrderProcessing"))
{
    foreach (var order in orders)
    {
        order.MapWithLogging<OrderDto>();
        scope.RecordMapping();
    }
}
// On dispose: [Mapsicle] Completed OrderProcessing: {MappingCount} mappings in {ElapsedMs:F2}ms
```

The scope counts only what you record with `RecordMapping()` and `RecordError()`. Mapping calls
inside it are not counted or tagged automatically. It logs through the logger `UseSerilog` set, so
call that first.

---

## Package 7: Mapsicle.Dapper

**Dapper integration** for mapping database query results directly to DTOs.

### Basic Usage

```csharp
using Mapsicle.Dapper;
using Dapper;

// Query and map in one call
var users = connection.QueryAndMap<User, UserDto>("SELECT * FROM Users").ToList();

// With parameters
var user = connection.QuerySingleAndMap<User, UserDto>(
    "SELECT * FROM Users WHERE Id = @Id",
    param: new { Id = 1 });
```

### Async Support

```csharp
// Async query and map
var users = await connection.QueryAndMapAsync<User, UserDto>("SELECT * FROM Users");

// Async single result
var user = await connection.QuerySingleAndMapAsync<User, UserDto>(
    "SELECT * FROM Users WHERE Id = @Id",
    param: new { Id = 1 });
```

### With Custom Configuration

```csharp
// Use a custom mapper configuration
var config = new MapperConfiguration(cfg =>
{
    cfg.CreateMap<User, UserSummaryDto>()
        .ForMember(d => d.FullName, opt => opt.MapFrom(s => $"{s.FirstName} {s.LastName}"));
});

var users = connection.QueryAndMap<User, UserSummaryDto>(
    "SELECT * FROM Users", config).ToList();

// Or use IMapper instance
var mapper = config.CreateMapper();
var users = connection.QueryAndMap<User, UserSummaryDto>(
    "SELECT * FROM Users", mapper).ToList();
```

### Transaction Support

```csharp
using var transaction = connection.BeginTransaction();

// Mappings work within transactions
var users = connection.QueryAndMap<User, UserDto>(
    "SELECT * FROM Users WHERE Active = 1",
    transaction: transaction).ToList();

transaction.Commit();
```

### Map Existing Dapper Results

```csharp
// Map existing IEnumerable from Dapper
var users = connection.Query<User>("SELECT * FROM Users");
var dtos = users.MapTo<User, UserDto>(mapper);
```

---

## Package 8: Mapsicle.AspNetCore

**Minimal API helpers**, map request/response bodies and validate them with endpoint filters.

### Endpoint Filters

`WithMappedRequest` and `WithValidatedMapping` map the request body and store the result on
`HttpContext.Items`. They do not touch the handler's own parameter, so declare the handler with
its original source type and read the mapped value through `GetMappedRequest<TDest>()`.

```csharp
using Mapsicle.AspNetCore;

// Map only
app.MapPost("/users", (CreateUserRequest req, HttpContext ctx) =>
{
    var user = ctx.GetMappedRequest<User>();
    return Results.Ok(user);
})
.WithMappedRequest<CreateUserRequest, User>();

// Map and validate; returns 400 with { errors = ... } when the validator fails
app.MapPost("/users", (CreateUserRequest req, HttpContext ctx) =>
{
    var user = ctx.GetMappedRequest<User>();
    return Results.Ok(user);
})
.WithValidatedMapping<CreateUserRequest, User, CreateUserRequestValidator>();
```

`GetMappedRequest<TDest>()` throws `InvalidOperationException` if the endpoint has neither filter
attached. There is also a `TryGetMappedRequest<TDest>(out TDest? mapped)` for callers that would
rather check than catch.

Mapper resolution checks `IMapper` (Mapsicle.Fluent), then `IMapperInstance` (registered by
Mapsicle.DependencyInjection's `AddMapsicle`), then falls back to the static `Mapper`. Validation
always runs regardless of which one is resolved.

---

## Package 9: Mapsicle.Json

**Map and serialize in one call**, with `System.Text.Json`.

```csharp
using Mapsicle.Json;

// Map to UserDto, then serialize the DTO
string? json = user.MapToJson<UserDto>();

// Deserialize to the type the JSON describes, then map that to the destination
UserDto? dto = json.MapFromJson<User, UserDto>();

// Collections
string? arrayJson = users.MapCollectionToJson<UserDto>();
List<UserDto> dtos = arrayJson.MapCollectionFromJson<User, UserDto>();
```

`MapFromJson` takes two type arguments: the first is what the JSON deserializes into, the second is
what that gets mapped to. There are also `MapToJsonBytes`, `MapToJsonAsync`, `MapFromJsonAsync`,
`MapFromJsonBytes`, `MapFromJsonDocument` and `MapFromJsonElement`, and an `IMapper` overload for
the fluent path. Every method takes optional `JsonSerializerOptions`; `JsonMappingOptions` has
presets for camelCase, snake_case, kebab-case, indented and strict.

---

## Package 10: Mapsicle.Caching

**Cache mapped results** in `IMemoryCache` or `IDistributedCache`.

```csharp
using Mapsicle.Caching;

// You choose the key. A later call with the same key returns the cached DTO,
// even if the source has changed since, until the entry expires (5 minute sliding by default).
var dto = user.MapToCached<UserDto>(memoryCache, $"user:{user.Id}");

memoryCache.InvalidateMappingCache($"user:{user.Id}");
```

`CachedMapper` wraps a fluent `IMapper` and keys each entry by the source's content, so a changed
source is mapped again rather than served stale. `InvalidateAll()` removes only the entries that
mapper created.

```csharp
var cached = new CachedMapper(mapper, memoryCache);
var dto = cached.Map<UserDto>(user);
```

`CachedMapper` and `MapToCachedAuto` cache a source only when its public properties and fields are
all of its state, all the way down. Anything else is mapped on every call and never stored, because
two such values can show the same public members and still differ, and no key can tell them apart:

- a `JsonElement`, `JsonDocument` or `JsonNode`, a stream, a delegate;
- a type with a private or internal field that is not the backing field of a public C#
  auto-property. A property written by hand over a field counts, with or without the `field`
  keyword, and so does a third-party value type that keeps its state private;
- a lazy sequence (a LINQ query, an iterator) and an array of more than one dimension;
- a dictionary, set or sorted collection whose comparer is not the default for its key type,
  `StringComparer.Ordinal`, `OrdinalIgnoreCase`, `InvariantCulture`, `InvariantCultureIgnoreCase`
  or `ReferenceEqualityComparer.Instance`. Any other comparer might compare in a way only it knows,
  and that includes the default comparer of another type, such as `EqualityComparer<object>.Default`
  in a `HashSet<Customer>`;
- a framework collection that holds more than its items and its comparer: `BlockingCollection`,
  `ConcurrentBag`, `ObservableCollection`, `PriorityQueue`, `FrozenSet`, `FrozenDictionary`, the
  non-generic `SortedList`, the immutable builders and everything in
  `System.Collections.Specialized`;
- a view the framework hands out over another collection, other than the ones listed below:
  `Hashtable.Synchronized`, `ArrayList.ReadOnly` and `ArrayList.Adapter`,
  `SortedSet.GetViewBetween`, and the `Keys` and `Values` of a `Hashtable` and of the sorted,
  read-only and immutable dictionaries;
- a `Collection<T>`, `ReadOnlyCollection<T>` or `ReadOnlyDictionary<,>` around a list or dictionary
  that is itself on this list;
- your own type built on a framework collection, when it has an enumerator of its own or overrides
  a member of that collection. The key is built from what the collection holds, and such a type can
  show something else;
- a `Uri` built with `UriCreationOptions.DangerousDisablePathAndQueryCanonicalization`.

What is cached:

- classes, records and structs of auto-properties, anonymous types, tuples and `KeyValuePair`;
- arrays, `List`, `LinkedList`, `Queue`, `Stack`, `ArrayList`, `BitArray`, `ConcurrentQueue` and
  `ConcurrentStack`;
- `Dictionary`, `HashSet`, `SortedSet`, `SortedDictionary`, `SortedList<,>`, `ConcurrentDictionary`
  and `Hashtable`, each together with its comparer, so a set that ignores case and one that does
  not are cached apart even with the same items. A collection EF Core creates for a navigation
  compares by reference and is cached;
- the immutable collections, `Collection<T>` and the read-only wrappers over any of the above, the
  `Keys` and the `Values` of a `Dictionary<,>`, and a collection expression assigned to
  `IEnumerable<T>`, `IReadOnlyCollection<T>` or `IReadOnlyList<T>`;
- your own type built on one of these, when the members it adds are auto-properties and it leaves
  the collection's enumerator and members as they are;
- `BigInteger`, `Complex`, `Version`, `Uri`, `IPAddress`, `DateOnly` and `TimeOnly`, and in an app
  on .NET 8 or later `Half`, `Int128` and `UInt128`.

`GenerateCacheKey` throws `NotSupportedException` for a source that is not cached.

What the key does not cover:

- **A cached result can share objects with the source it was mapped from.** A member whose type the
  destination uses as it is (a `List<string>`, a nested object) is copied by reference, so the
  cached result holds the first source's list. If that source changes the list later, every caller
  served from the cache sees the change. Give the destination its own types for such members, or do
  not change a source after it has been cached.
- Capacity, for every collection listed above. Two lists, sets, dictionaries or queues with the same
  items and different capacity share a result.
- The array behind an `ImmutableArray<T>`. `ImmutableArray.Create<object>("a")` and
  `ImmutableArray.Create("a").As<object>()` share a result, and only the second casts back with
  `As<string>()`.
- The culture of the thread. A destination that sorts by culture, such as a `SortedSet<string>` with
  the default comparer filled from a list, keeps the order of the culture it was first mapped under.
- `[CompilerGenerated]` written by hand on a getter. The attribute is how a getter the compiler
  wrote is told from one written by hand over the `field` keyword, so a getter that carries it is
  taken to return its field unchanged.
- Whether two members hold one instance or two equal ones of a `string`, `Version`, `Uri` or
  `IPAddress`. Those are keyed by their text, so a resolver that compares two such members by
  reference gets the cached answer of the first source.

The async methods (`MapToCachedAsync`, `MapCollectionToCachedAsync`) work against
`IDistributedCache` and store the mapped value as JSON, and only when it reads back identical. A
destination that is not cacheable by the rules above is mapped on every call, and so is one whose
dictionary or set has a comparer JSON does not carry. That is every comparer but the default,
`StringComparer.Ordinal` included. An entry stored by 2.5.0 or earlier is not read, so the first
call for its key after an upgrade maps again, and replaces it when the result is one that is
stored. Otherwise the old entry stays in the cache and is not used.

---

## Package 11: Mapsicle.Audit

**See what a mapping did, or what it would change.**

```csharp
using Mapsicle.Audit;

var result = user.MapWithAudit<UserDto>();
UserDto dto = result.GetValueOrThrow();
IEnumerable<string> missed = result.Audit.UnmappedProperties;   // destination members nothing filled

// Map, then compare against what you already have
var detected = request.MapAndDetectChanges(existingDto);
if (detected.HasChanges)
{
    foreach (var change in detected.Changes)
    {
        Console.WriteLine($"{change.PropertyName}: {change.OldValue} to {change.NewValue}");
    }
}

// Compare any two instances of one type
List<PropertyChange> diff = before.Diff(after);
```

`Diff` compares a collection property element by element, so two lists with the same contents in
the same order are not a change. Any other property is compared with `Equals`, which for a nested
class without its own `Equals` means by reference: two equal `Address` instances count as a change.

---

## Package 12: Mapsicle.DataAnnotations

**Map and validate against `System.ComponentModel.DataAnnotations` attributes**, with no extra
validation library.

```csharp
using Mapsicle.DataAnnotations;

var result = request.MapAndValidateAnnotations<User>();

if (!result.IsValid)
{
    // { "Email": ["The Email field is required."] }
    IDictionary<string, string[]> errors = result.ErrorsByProperty;
}

// Or validate something you already have
bool ok = user.IsValidAnnotations();
List<ValidationResult> problems = user.GetValidationErrors();
```

A null source is a failed result, not an exception. `Match`, `OnSuccess` and `OnFailure` are there
if you prefer not to branch on `IsValid`.

---

## Package 13: Mapsicle.Compat

**Code written for AutoMapper 9 to 14, with only the package changed.** `Profile`, `IMapper`,
`CreateMap`, `AddAutoMapper` and `ProjectTo` keep their names and namespaces, so the code stays as it is.
It follows AutoMapper 14.0.0. A graph too deep for the thread's stack throws
`MappingTooDeepException`, where AutoMapper 14 ends the process.

[The command below](#keep-your-code-one-command) puts it in for you. By hand it is one line:

```diff
-    <PackageReference Include="AutoMapper" Version="14.0.0" />
+    <PackageReference Include="Mapsicle.Compat" Version="..." />
```

Every difference is in [compat-differences.md](docs/compat-differences.md). It is an independent project,
not affiliated with AutoMapper. The parts adapted from the MIT licensed 14.0.0 are listed in
`THIRD-PARTY-NOTICES.md`.

---

## Migration from AutoMapper

There are two ways. Most codebases want the first one.

### Keep your code: one command

```bash
dotnet tool install --global Mapsicle.Migrate
mapsicle-migrate path/to/your/repository --dry-run
mapsicle-migrate path/to/your/repository
```

The second line prints the changes and writes nothing. The third one:

1. Stops if git has uncommitted changes, so commit first. If your build output is in git, commit that too, or pass `--allow-dirty`.
2. Runs your tests.
3. Replaces the AutoMapper package with `Mapsicle.Compat`.
4. Runs your tests again and names every test that passed before and does not pass now.

Your profiles, `IMapper`, `AddAutoMapper` and `ProjectTo` calls stay as they are. `using AutoMapper;`
stays too, and that is the finished state: the names now come from `Mapsicle.Compat`. The version it
writes is the command's own. `AutoMapper.Extensions.Microsoft.DependencyInjection` goes as well,
because the drop-in has `AddAutoMapper` in it.

The options you are most likely to need. `--help` lists all of them, with the exit codes.

| Option | What it does |
| :----- | :----------- |
| `--only automapper` | Leaves MediatR, MassTransit, FluentAssertions and EPPlus alone. Without it the command also [moves those](docs/moving-off-paid-libraries.md) where the version in use charges |
| `--rollback-on-failure` | Puts every file back when a test that passed before does not pass after |
| `--source <feed>` | Adds your own package feed, as a folder or an address |
| `--report result.md` | Writes down what changed and what was refused |

It refuses, and says why, when another package you use still needs AutoMapper. Tests that never reach
your maps cannot notice a wrong one, and neither can tests that replace `IMapper` with a mock. If yours
do that, map a few real objects before and after and compare them. If the shell does not find the
command, add `~/.dotnet/tools` to your `PATH`. To install a prerelease, add `--version` and its
number to the first line. The [guide](docs/migrating-from-automapper.md#the-one-command)
has every exit code and refusal, and [compat-differences.md](docs/compat-differences.md) lists where
`Mapsicle.Compat` behaves differently from AutoMapper on purpose.

### Rewrite to Mapsicle's own API

The rest of this section is for this second way. You can also do the first one now and this later, one
area at a time.

### API Compatibility

| AutoMapper                 | Mapsicle                              |
| :------------------------- | :------------------------------------ |
| `CreateMap<S,D>()`         | Same.                                 |
| `ForMember().MapFrom()`    | Same.                                 |
| `.Ignore()`                | Same.                                 |
| `BeforeMap/AfterMap`       | Same.                                 |
| `Include<Derived>()`       | Same.                                 |
| `ConstructUsing()`         | Different: the factory's object is kept as built. Convention mapping does not run after it, so a member the factory does not set stays default. `ForMember` and `AfterMap` still apply. |
| `services.AddAutoMapper()` | `services.AddMapsicle()`              |
| `_mapper.Map<T>()`         | `mapper.Map<T>()` or `obj.MapTo<T>()` |

### Step-by-Step Migration Guide

#### 1. Identify Your AutoMapper Usage

**Simple mappings (no profiles)** → Use core `Mapsicle` package
**Profiles with configuration** → Use `Mapsicle.Fluent`. A profile can stay a class, see step 3
**EF Core ProjectTo** → Use `Mapsicle.EntityFramework`

#### 2. Install Packages

```bash
dotnet remove package AutoMapper
dotnet remove package AutoMapper.Extensions.Microsoft.DependencyInjection
dotnet add package Mapsicle.Fluent  # Includes core
```

#### 3. Convert Profiles to Configuration

**Before (AutoMapper):**
```csharp
public class UserProfile : Profile
{
    public UserProfile()
    {
        CreateMap<User, UserDto>()
            .ForMember(d => d.FullName, opt => opt.MapFrom(s => s.FirstName + " " + s.LastName));
    }
}
```

**After (Mapsicle):** the base class changes, and `CreateMap` moves from the constructor to `Configure`.
```csharp
public class UserProfile : MapsicleProfile
{
    protected override void Configure()
    {
        CreateMap<User, UserDto>()
            .ForMember(d => d.FullName, opt => opt.MapFrom(s => s.FirstName + " " + s.LastName));
    }
}
```

#### 4. Update DI Registration

**Before:**
```csharp
services.AddAutoMapper(typeof(UserProfile).Assembly);
```

**After:**
```csharp
services.AddMapsicle(cfg =>
{
    cfg.AddProfile<UserProfile>();
    cfg.CreateMap<Order, OrderDto>();    // a map does not need a profile
}, validateConfiguration: true);
```

#### 5. Update Mapping Calls

**Before:**
```csharp
public class UserService
{
    private readonly IMapper _mapper;

    public UserService(IMapper mapper) => _mapper = mapper;

    public UserDto GetUser(User user) => _mapper.Map<UserDto>(user);
}
```

**After (same interface!):**
```csharp
public class UserService
{
    private readonly IMapper _mapper;

    public UserService(IMapper mapper) => _mapper = mapper;

    public UserDto GetUser(User user) => _mapper.Map<UserDto>(user);
}
```

A map with no configuration does not need the mapper at all: `user.MapTo<UserDto>()`.

### Known Incompatibilities

These are about Mapsicle's own API. For `Mapsicle.Compat` see [compat-differences.md](docs/compat-differences.md).

❌ **Not Supported:**
- `IMemberValueResolver` interface - use `ResolveUsing(func)` instead
- `ITypeConverter` interface - use `CreateConverter<T, U>()` instead
- `Condition` that looks at the destination or at the member's value. `opt.Condition(s => s.IsActive)` gets the source only
- MaxDepth per individual mapping (only global `Mapper.MaxDepth`)

✅ **Now Supported (via extension packages):**
- Custom naming conventions → `Mapsicle.NamingConventions`
- Post-mapping validation → `Mapsicle.Validation`

⚠️ **Behavioral Differences:**
- **Circular references**: Mapsicle returns the default where an instance repeats, with no configuration. AutoMapper keeps the reference with no configuration. `Mapper.PreserveReferences = true` makes Mapsicle keep it too.
- **Very deep graphs**: Mapsicle throws an `InvalidOperationException` you can catch where the thread's stack cannot hold the graph, instead of overflowing it or returning part of the graph
- **Unmapped properties**: Both ignore, but Mapsicle has `GetUnmappedProperties<T, U>()` for validation
- **Null handling**: Both return null for null source, but Mapsicle is more aggressive with null-safe navigation

---

## Troubleshooting

### Common Issues

#### Issue: Properties Not Mapping

**Symptom:** Destination properties remain default/null after mapping

**Causes & Solutions:**

1. **Property name mismatch**
   ```csharp
   // Problem: Source has "UserName", destination has "Name"

   // Solution 1: Use [MapFrom] attribute
   public class UserDto
   {
       [MapFrom("UserName")]
       public string Name { get; set; }
   }

   // Solution 2: Use Fluent configuration
   cfg.CreateMap<User, UserDto>()
       .ForMember(d => d.Name, opt => opt.MapFrom(s => s.UserName));
   ```

2. **Property not readable/writable**
   ```csharp
   // ❌ Won't map (no setter)
   public string Name { get; }

   // ✅ Will map
   public string Name { get; set; }

   // ✅ Also works (init setter)
   public string Name { get; init; }
   ```

3. **Type incompatibility**
   ```csharp
   // Check which properties can't map
   var unmapped = Mapper.GetUnmappedProperties<User, UserDto>();
   Console.WriteLine($"Unmapped: {string.Join(", ", unmapped)}");
   ```

#### Issue: `InvalidOperationException`, "The graph is too deep for this thread's stack"

**Cause:** The graph nests deeper than the thread's stack can hold. Mapsicle maps a graph with no cycle
in it whole, or throws this. It does not return part of it. On a 1 MB thread that is somewhere between
420 and 4,000 levels, measured on .NET 8 and .NET 10, x64, in a process that had mapped nothing
before. It depends on the types and the mapper: a tree of sets through the fluent mapper is the low
end and a chain of records through the static mapper the high one.
A larger `MaxDepth` does not change it.

**Solutions:**
```csharp
// Solution 1: Map on a thread with a larger stack. Catch in the thread: nothing outside it can
NodeDto? dto = null;
var thread = new Thread(() => dto = node.MapTo<NodeDto>(), maxStackSize: 256 * 1024 * 1024);
thread.Start();
thread.Join();

// Solution 2: Leave out the member that nests
public class User
{
    public int Id { get; set; }

    [IgnoreMap]
    public List<Order> Orders { get; set; }
}
```

#### Issue: Poor Collection Mapping Performance

**Symptom:** Mapping 10,000+ items is slow

**Solutions:**
```csharp
// ❌ Don't: Map items individually
foreach (var user in users)
{
    dtos.Add(user.MapTo<UserDto>());
}

// ✅ Do: Map entire collection
var dtos = users.MapTo<UserDto>();  // 20% faster with cached mapper

// ✅ Do: Pre-warm cache at startup for frequently used types
new User().MapTo<UserDto>();
new Order().MapTo<OrderDto>();
```

#### Issue: Memory Growth in Long-Running Apps

**Symptom:** Memory usage grows over time

**Cause:** Unbounded cache with many dynamic type combinations

**Solution:**
```csharp
// Enable memory-bounded LRU cache
Mapper.UseLruCache = true;
Mapper.MaxCacheSize = 1000;  // Adjust based on # of unique type pairs

// Monitor cache performance
var stats = Mapper.CacheInfo();
if (stats.HitRatio < 0.8)
{
    // Consider increasing cache size
    Mapper.MaxCacheSize = 2000;
}
```

#### Issue: EF Core ProjectTo Not Working

**Symptom:** Exception thrown or results incorrect

**Common Causes:**
1. **Missing configuration**
   ```csharp
   // ❌ Don't use convention mapping with complex expressions
   var dtos = context.Orders.ProjectTo<Order, OrderDto>().ToList();

   // ✅ Pass configuration for ForMember expressions
   var config = new MapperConfiguration(cfg =>
   {
       cfg.CreateMap<Order, OrderDto>()
           .ForMember(d => d.CustomerName, opt => opt.MapFrom(s => s.Customer.Name));
   });
   var dtos = context.Orders.ProjectTo<Order, OrderDto>(config).ToList();
   ```

2. **Non-translatable expressions**
   ```csharp
   // ❌ Method calls that don't translate to SQL
   cfg.CreateMap<User, UserDto>()
       .ForMember(d => d.Name, opt => opt.ResolveUsing(u => FormatName(u)));

   // ✅ Use expressions that translate to SQL
   cfg.CreateMap<User, UserDto>()
       .ForMember(d => d.Name, opt => opt.MapFrom(u => u.FirstName + " " + u.LastName));
   ```

### Debugging Tips

```csharp
// 1. Enable verbose logging
Mapper.Logger = msg => _logger.LogDebug($"[Mapsicle] {msg}");

// 2. Validate mapping at startup
#if DEBUG
Mapper.AssertMappingValid<User, UserDto>();
#endif

// 3. Check configuration in fluent mapper
config.AssertConfigurationIsValid();

// 4. Monitor cache statistics
var stats = Mapper.CacheInfo();
_logger.LogInformation($"Cache: {stats.Total} entries, Hit ratio: {stats.HitRatio:P1}");

// 5. Use MapperFactory for isolated testing
using var mapper = MapperFactory.Create(new MapperOptions
{
    MaxDepth = 16,
    Logger = Console.WriteLine
});
var dto = mapper.MapTo<UserDto>(user);
```

---

## Mapping Untrusted Input

A mapper copies every matching property it can. Pointed at a request body it will set anything
whose name lines up, including a property the caller had no business setting. This is true of
every convention-based mapper, Mapsicle included, and it is worth stating plainly rather than
leaving for you to discover:

```csharp
// An attacker controls the keys.
var body = new Dictionary<string, object?>
{
    ["Email"] = "user@example.com",
    ["IsAdmin"] = true,          // not a field the caller should decide
};

var account = body.MapTo<Account>();   // account.IsAdmin is now true
```

**Map untrusted input into a DTO that holds only the fields a caller may set**, then map that
into your entity:

```csharp
public class AccountUpdateDto        // no IsAdmin, no Balance
{
    public string Email { get; set; } = "";
}

var dto = body.MapTo<AccountUpdateDto>();
dto.Map(existingAccount);            // reaches nothing the DTO does not declare
```

Where a shared type is unavoidable, `[IgnoreMap]` is an enforceable control. It is honoured on
every entry point, including the dictionary path, for a member filled through its setter and for
one filled through a constructor parameter of the same name, as in a positional record. It has
three limits:

- The attribute is found through the property named like the parameter. A constructor that takes
  `admin` and assigns it to an `[IgnoreMap] IsAdmin` is still filled, because the constructor body
  is not read. Name the parameter after the property, or keep the member out of the constructor.
- `MapFromJsonElement` and `MapFromJsonDocument` in Mapsicle.Json throw `InvalidOperationException`
  when the serializer contract has a property that can write and that they cannot tie to a member
  of the type, instead of deserializing unchecked. That is a property a resolver modifier adds
  under a name no member has. One with no setter is passed over when the type has a parameterless
  constructor and nothing asks the serializer to populate. With a System.Text.Json 8 generated
  context (net8.0) it is also a property a modifier renames to such a name, every type in an app
  published with NativeAOT, and, in an app trimmed without NativeAOT, a class built through a
  constructor with parameters that has a `[JsonIgnore]` property nothing else reads. Rooting the
  assembly that holds the types with `TrimmerRootAssembly` lifts the two trimmed cases.
- With a System.Text.Json 8 generated context the member behind a JSON property is found by name.
  Where two members the serializer reads share a JSON name and one is marked `[IgnoreMap]`, as
  when a public `new` property hides an ignored one, neither is filled. A resolver modifier that
  removes one member's property and gives its name to the property of an `[IgnoreMap]` member has
  that member written, so do not rename onto another member's name. In an app trimmed without
  NativeAOT, an ignored constructor member gets the default of its type, not the default its
  parameter declares, when the payload carries its key, unless the assembly is rooted.

What Mapsicle does guarantee about untrusted values:

- **Values are copied, never interpreted.** Nothing in a string is parsed, executed or sanitised.
  A value containing SQL, script or format-string syntax arrives byte for byte.
- **A value of the wrong type is dropped**, not coerced and not thrown. A caller cannot use a type
  mismatch to crash a request handler or to smuggle a value through a loose conversion.
  Before 2.0.0 this was true of the object entry point and false of the dictionary one, which ran
  `Convert.ChangeType` on anything `IConvertible`. Both now behave the same. If you need the old
  parsing (a form post arrives as strings, and that is a legitimate reason to want it), set
  `Mapper.CoerceDictionaryValues = true` and it parses with the invariant culture. Lossless widening,
  enum and nullable conversions are unaffected and apply either way.
- **Unknown keys are ignored** rather than throwing.
- **Conversions do not depend on where the process runs.** Numbers and dates format with the
  invariant culture, so the same input produces the same output in every region.

One thing this list deliberately does not claim is a deep copy. A destination member that can hold
the source instance as it is receives that instance, on every entry point, so mutating the source
afterwards reaches into the destination. That is the same choice AutoMapper makes and it is what
keeps mapping allocation-free beyond the destination object, but if you map onto a long-lived
domain entity it is worth knowing. `DataIntegrityTests` pins it. The one exception is a
`Mapsicle.Fluent` configuration holding a map from that member's type to itself: the member is
then mapped through that map, as AutoMapper does, and the destination gets its own instance.

All of this is covered by `UntrustedInputTests` and `DataIntegrityTests` in `tests/Mapsicle.Tests`.
A failure there means one of these statements stopped being true.

## Known Limitations

### Feature Limitations

❌ **Not Supported:**
- Async mapping operations
- Source/destination value injection (context passing)
- Open generic types
- Explicit type conversion configuration beyond built-ins

✅ **Supported via Extension Packages:**
- Custom naming conventions (PascalCase ↔ snake_case) → `Mapsicle.NamingConventions`
- Post-mapping validation → `Mapsicle.Validation`

⚠️ **Partial Support:**
- Cycles are not preserved. A self-referencing object maps once, and the member that points back at it is left null, where AutoMapper keeps the reference. A fluent self-map such as `CreateMap<Node, Node>()` keeps it, pointing at the copy. `Mapper.PreserveReferences` and `MapperOptions.PreserveReferences` keep it for every type except one with value equality.
- An element of a collection passed to a constructor that leads back to an object still being constructed is null, as a back-reference is elsewhere, even under a fluent self-map: the copy does not exist until the constructor returns. A constructor that rejects null elements throws for this shape. A member with a setter, such as a record's, holds the copy instead, unless it is filled while the object it leads back to is still being constructed: then it is null too.
- EF Core ProjectTo works with `ForMember` expressions. A member with a `ResolveUsing` delegate or a `Condition` is left out of the projection

### Behavioral Differences from AutoMapper

- **Circular references**: The member that points back at an instance already being mapped into the same type is left null. A fluent pair that maps a type onto itself, such as `CreateMap<Node, Node>()`, is the exception: it copies each instance once per call, and the member that points back holds that copy. Nothing throws, and the reference is not preserved
- **Null safety**: More aggressive null-safe navigation (fewer NullReferenceException). A null
  reference-typed source mapped to a `string` destination yields `null` rather than throwing.
- **`Map(destination)` is not atomic**: it writes properties in order, so a setter that throws
  part-way leaves the earlier ones already written. Map into a fresh instance if you need
  all-or-nothing.
- **Exceptions from your accessors propagate unwrapped**: a getter throwing
  `InvalidOperationException` surfaces as `InvalidOperationException`, not wrapped in
  `TargetInvocationException`.
- **Unmapped properties**: Silent (use `GetUnmappedProperties` for validation)
- **Cache behavior**: Default is unbounded (must opt-in to LRU)

### Platform Support

| .NET Version | Mapsicle Support |
|:-------------|:-----------------|
| .NET 10.0 | ✅ Fully supported, tested on every build |
| .NET 8.0 | ✅ Fully supported, tested on every build (end of life 10 Nov 2026) |
| .NET 6.0-7.0 | ✅ Via .NET Standard 2.0 |
| .NET 5.0 | ✅ Via .NET Standard 2.0 |
| .NET Core 2.0+ | ✅ Via .NET Standard 2.0 |
| .NET Framework 4.6.1+ | ✅ Via .NET Standard 2.0 |

The netstandard2.0 assemblies are exercised by their own test project, which forces that
asset rather than the net8.0 one and asserts it really loaded it. Before 2.0.0 they were
built, packed and published without a test ever loading them.

---

## API Reference

### Core Extensions (`using Mapsicle`)

#### `MapTo<T>(this object source)`

Maps a source object to a new instance of type T.

**Parameters:**
- `source` - The source object to map from

**Returns:**
- `T?` - New instance of T with mapped properties, or `default(T)` if source is null or max depth exceeded

**Example:**
```csharp
var dto = user.MapTo<UserDto>();
```

---

#### `MapTo<T>(this IEnumerable source)`

Maps a collection to a List<T>.

**Parameters:**
- `source` - The source collection

**Returns:**
- `List<T>` - New list with mapped items (empty if source is null)

**Optimization:** Pre-allocates capacity if source implements ICollection

**Example:**
```csharp
List<UserDto> dtos = users.MapTo<UserDto>();
```

---

#### `Map<TDest>(this object source, TDest destination)`

Updates an existing destination object from source.

**Parameters:**
- `source` - The source object
- `destination` - The destination object to update

**Returns:**
- `TDest` - The updated destination (same instance)

**Example:**
```csharp
source.Map(existingDto);  // Updates existingDto in-place
```

---

#### `ToDictionary(this object source)`

Converts an object to a dictionary of property name/value pairs.

**Returns:**
- `Dictionary<string, object?>` - Case-insensitive dictionary

**Example:**
```csharp
var dict = user.ToDictionary();
```

---

#### `MapTo<T>(this IDictionary<string, object?> source) where T : new()`

Maps a dictionary to an object.

**Constraints:**
- T must have a parameterless constructor

**Example:**
```csharp
var user = dict.MapTo<User>();
```

---

### Static Mapper Configuration

#### `Mapper.MaxDepth`
- **Type:** `int`
- **Default:** `32`
- **Description:** The depth past which every instance on the path is checked for a repeat (circular
  reference protection). A type that can hold its own type again is checked from the first level. It is
  not a limit: a graph with no cycle in it maps whole however deep it is, or throws
  `InvalidOperationException` where the thread's stack cannot hold it

```csharp
Mapper.MaxDepth = 64;
```

---

#### `Mapper.UseLruCache`
- **Type:** `bool`
- **Default:** `false`
- **Description:** Enables memory-bounded LRU cache. Clears all caches when changed.

```csharp
Mapper.UseLruCache = true;
```

---

#### `Mapper.MaxCacheSize`
- **Type:** `int`
- **Default:** `1000`
- **Description:** Maximum cache entries when UseLruCache is enabled

```csharp
Mapper.MaxCacheSize = 2000;
```

---

#### `Mapper.Logger`
- **Type:** `Action<string>?`
- **Default:** `null`
- **Description:** Logger for diagnostic messages (depth warnings, etc)

```csharp
Mapper.Logger = msg => _logger.LogDebug(msg);
```

---

#### `Mapper.ClearCache()`
Clears all cached mapping delegates.

```csharp
Mapper.ClearCache();
```

---

#### `Mapper.CacheInfo()`
- **Returns:** `MapperCacheInfo` - Current cache statistics

```csharp
var stats = Mapper.CacheInfo();
Console.WriteLine($"Total: {stats.Total}, Hit Ratio: {stats.HitRatio:P1}");
```

---

#### `Mapper.AssertMappingValid<TSource, TDest>()`
Validates mapping configuration. Throws `InvalidOperationException` if unmapped properties exist.

```csharp
Mapper.AssertMappingValid<User, UserDto>();
```

---

#### `Mapper.GetUnmappedProperties<TSource, TDest>()`
- **Returns:** `List<string>` - Names of destination properties that cannot be mapped

```csharp
var unmapped = Mapper.GetUnmappedProperties<User, UserDto>();
```

---

### MapperFactory

#### `MapperFactory.Create(MapperOptions? options = null)`
Creates an isolated mapper instance with independent cache and depth tracking.

**Parameters:**
- `options` - Optional configuration (MaxDepth, Logger, MaxCacheSize). An instance's caches are
  always LRU and bounded by `MaxCacheSize`; `Mapper.UseLruCache` applies to the static mapper only.

**Returns:**
- `IDisposable` mapper instance

**Example:**
```csharp
using var mapper = MapperFactory.Create(new MapperOptions
{
    MaxDepth = 16,
    MaxCacheSize = 100,
    Logger = Console.WriteLine
});
var dto = mapper.MapTo<UserDto>(user);
```

---

### Fluent API (`using Mapsicle.Fluent`)

#### `MapperConfiguration`

```csharp
var config = new MapperConfiguration(cfg =>
{
    cfg.CreateMap<User, UserDto>()
        .ForMember(d => d.FullName, opt => opt.MapFrom(s => s.FirstName + " " + s.LastName))
        .ForMember(d => d.Password, opt => opt.Ignore())
        .ForMember(d => d.IsActive, opt => opt.Condition(s => s.Status == "Active"))
        .BeforeMap((src, dest) => Console.WriteLine("Mapping started"))
        .AfterMap((src, dest) => dest.MappedAt = DateTime.UtcNow)
        .Include<PowerUser, PowerUserDto>()
        .ConstructUsing(src => new UserDto(src.Id))
        .ReverseMap();

    cfg.CreateConverter<Money, decimal>(m => m.Amount);
});

config.AssertConfigurationIsValid();
var mapper = config.CreateMapper();
```

#### Configuration Methods

- **`ForMember<TMember>()`** - Configure individual member mapping
  - `opt.MapFrom(expr)` - Map from custom expression
  - `opt.Ignore()` - Don't map this member
  - `opt.Condition(pred)` - Conditional mapping
  - `opt.ResolveUsing(func)` - Custom resolver function

- **`BeforeMap(action)`** - Execute action before mapping
- **`AfterMap(action)`** - Execute action after mapping
- **`Include<TDerived, TDest>()`** - Polymorphic mapping support
- **`ConstructUsing(factory)`** - Custom object construction
- **`ReverseMap()`** - Create reverse mapping
- **`CreateConverter<TSource, TDest>(converter)`** - Global type converter

---

### EntityFramework Extensions (`using Mapsicle.EntityFramework`)

#### `ProjectTo<TSource, TDest>(this IQueryable<TSource> query, MapperConfiguration? config = null)`

Translates mapping to SQL expression (executed in database).

**Parameters:**
- `query` - Source EF Core queryable
- `config` - Optional mapper configuration for custom mappings

**Returns:**
- `IQueryable<TDest>` - Queryable projection

**Example:**
```csharp
var dtos = await context.Users
    .Where(u => u.IsActive)
    .ProjectTo<User, UserDto>(config)
    .ToListAsync();
```

---

### Validation Extensions (`using Mapsicle.Validation`)

#### `MapAndValidate<TDest, TValidator>(this IMapper mapper, object? source)`

Maps source to destination and validates using the specified validator type.

**Type Parameters:**
- `TDest` - Destination type
- `TValidator` - FluentValidation validator type (must have parameterless constructor)

**Returns:**
- `MapperValidationResult<TDest>` - Contains `IsValid`, `Value`, `Errors`, `ErrorsByProperty`

**Example:**
```csharp
var result = mapper.MapAndValidate<User, UserDto, UserDtoValidator>(user);
if (result.IsValid) return result.Value;
```

---

#### `MapAndValidate<TDest>(this IMapper mapper, object? source, IValidator<TDest> validator)`

Maps source to destination and validates using a provided validator instance.

**Example:**
```csharp
var validator = new UserDtoValidator();
var result = mapper.MapAndValidate<UserDto>(user, validator);
```

---

#### `Validate<T, TValidator>(this T value)`

Validates an existing object using the specified validator type.

**Example:**
```csharp
var result = dto.Validate<UserDto, UserDtoValidator>();
```

---

### NamingConventions Extensions (`using Mapsicle.NamingConventions`)

#### `MapWithConvention<TSource, TDest>(this TSource source, NamingConvention sourceConvention, NamingConvention destConvention)`

Maps source to destination with naming convention transformation.

**Parameters:**
- `sourceConvention` - The naming convention of source properties
- `destConvention` - The naming convention of destination properties

**Returns:**
- `TDest?` - New instance with convention-matched properties

**Example:**
```csharp
var dto = apiResponse.MapWithConvention<ApiResponse, UserDto>(
    NamingConvention.SnakeCase,
    NamingConvention.PascalCase);
```

---

#### `ConvertName(this string name, NamingConvention from, NamingConvention to)`

Converts a property name from one convention to another.

**Example:**
```csharp
var snakeName = "UserName".ConvertName(NamingConvention.PascalCase, NamingConvention.SnakeCase);
// Result: "user_name"
```

---

#### `NamingConvention.NamesMatch(string sourceName, NamingConvention sourceConvention, string destName, NamingConvention destConvention)`

Checks if two names match when their conventions are applied.

**Example:**
```csharp
bool match = NamingConvention.NamesMatch("user_id", NamingConvention.SnakeCase, "UserId", NamingConvention.PascalCase);
// Result: true
```

---

### Serilog Extensions (`using Mapsicle.Serilog`)

#### `SerilogExtensions.UseSerilog(ILogger logger, Action<LoggingOptions>? configure = null)`

Sets the logger every `MapWithLogging` call writes to, and routes `Mapper.Logger` to it.

```csharp
SerilogExtensions.UseSerilog(Log.Logger, o => o.SlowMappingThreshold = TimeSpan.FromMilliseconds(50));
```

---

#### `MapWithLogging<TDest>(this object? source)`

Maps with timing, logged at Information. A failure is logged at Error and rethrown. Returns `TDest?`.

```csharp
var dto = user.MapWithLogging<UserDto>();
```

---

#### `MapCollectionWithLogging<TDest>(this IEnumerable? source)`

Maps a collection and logs the count and total time. Returns `List<TDest>`, empty for a null source.

```csharp
var dtos = users.MapCollectionWithLogging<UserDto>();
```

---

#### `LoggingOptions.SlowMappingThreshold`

- **Type:** `TimeSpan?`
- **Default:** `null` (no slow-mapping warnings)

Set through the `configure` action of `UseSerilog`.

---

#### `SerilogExtensions.BeginMappingScope(string operationName)`

Returns a `MappingLoggingScope`. Call `RecordMapping()` and `RecordError()` on it; disposing logs
the totals and elapsed time.

---

### Dapper Extensions (`using Mapsicle.Dapper`)

#### `QueryAndMap<TSource, TDest>(this IDbConnection connection, string sql, ...)`

Executes a SQL query and maps results to destination type.

**Overloads:**
- `QueryAndMap<TSource, TDest>(sql, param?, transaction?, commandTimeout?)` - Auto-mapping
- `QueryAndMap<TSource, TDest>(sql, MapperConfiguration, param?, ...)` - With configuration
- `QueryAndMap<TSource, TDest>(sql, IMapper, param?, ...)` - With mapper instance

**Returns:**
- `IEnumerable<TDest>` - Mapped results

**Example:**
```csharp
var users = connection.QueryAndMap<User, UserDto>("SELECT * FROM Users").ToList();
```

---

#### `QueryAndMapAsync<TSource, TDest>(this IDbConnection connection, string sql, ...)`

Async version of QueryAndMap.

**Example:**
```csharp
var users = await connection.QueryAndMapAsync<User, UserDto>("SELECT * FROM Users");
```

---

#### `QuerySingleAndMap<TSource, TDest>(this IDbConnection connection, string sql, ...)`

Executes a query expecting a single result and maps it.

**Returns:**
- `TDest?` - Mapped result or null

**Example:**
```csharp
var user = connection.QuerySingleAndMap<User, UserDto>(
    "SELECT * FROM Users WHERE Id = @Id", param: new { Id = 1 });
```

---

#### `QueryFirstAndMap<TSource, TDest>(this IDbConnection connection, string sql, ...)`

Executes a query and maps the first result.

**Returns:**
- `TDest?` - First mapped result or null

**Example:**
```csharp
var user = connection.QueryFirstAndMap<User, UserDto>("SELECT * FROM Users ORDER BY CreatedAt DESC");
```

---

#### `MapTo<TSource, TDest>(this IEnumerable<TSource>? source, IMapper mapper)`

Maps an existing collection using a provided mapper.

**Returns:**
- `List<TDest>` - Mapped results

**Example:**
```csharp
var users = connection.Query<User>("SELECT * FROM Users");
var dtos = users.MapTo<User, UserDto>(mapper);
```

---

## Complete Feature List

### Core Features
- ✅ Zero-config convention mapping
- ✅ Collection mapping (List, Array, IEnumerable)
- ✅ Dictionary mapping (object ↔ Dictionary)
- ✅ Flattening (`AddressCity` → `Address.City`)
- ✅ Nullable type coercion (`T` ↔ `T?`)
- ✅ Enum to numeric conversion
- ✅ Nested object mapping
- ✅ Case-insensitive property matching
- ✅ Record type support (positional parameters)
- ✅ Anonymous type support
- ✅ Circular reference protection
- ✅ Thread-safe caching

### Advanced Features
- ✅ `[MapFrom]` attribute
- ✅ `[IgnoreMap]` attribute
- ✅ Fluent configuration API
- ✅ ForMember custom expressions
- ✅ BeforeMap/AfterMap hooks
- ✅ Polymorphic mapping (`.Include<>`)
- ✅ Custom construction (`.ConstructUsing`)
- ✅ Global type converters
- ✅ Conditional mapping
- ✅ ReverseMap
- ✅ DI integration
- ✅ Configuration validation

### Enterprise Features
- ✅ LRU cache option (memory-bounded)
- ✅ Cache statistics (hits, misses, ratio)
- ✅ PropertyInfo caching
- ✅ Lock-free reads
- ✅ Isolated mapper instances
- ✅ Configurable depth limits
- ✅ Diagnostic logging
- ✅ Unmapped property detection

### EF Core Features
- ✅ ProjectTo with SQL translation
- ✅ ForMember in ProjectTo
- ✅ Flattening in SQL
- ✅ Nested projection
- ✅ Type coercion in queries

### Validation Features (Mapsicle.Validation)
- ✅ MapAndValidate with FluentValidation
- ✅ Validator type parameter
- ✅ Validator instance injection
- ✅ Validation result with IsValid, Errors
- ✅ ErrorsByProperty dictionary
- ✅ GetValueOrThrow pattern
- ✅ Validator caching

### Naming Convention Features (Mapsicle.NamingConventions)
- ✅ PascalCase convention
- ✅ camelCase convention
- ✅ snake_case convention
- ✅ kebab-case convention
- ✅ MapWithConvention extension
- ✅ ConvertName string extension
- ✅ NamesMatch cross-convention comparison
- ✅ Property mapping cache

### Serilog Features (Mapsicle.Serilog)
- ✅ UseSerilog global integration
- ✅ MapWithLogging extension
- ✅ MapCollectionWithLogging extension
- ✅ Slow mapping warnings
- ✅ BeginMappingScope for batch totals
- ✅ Structured logging with properties
- ✅ Configurable thresholds

### Dapper Features (Mapsicle.Dapper)
- ✅ QueryAndMap / QueryAndMapAsync
- ✅ QuerySingleAndMap / QuerySingleAndMapAsync
- ✅ QueryFirstAndMap / QueryFirstAndMapAsync
- ✅ Transaction support
- ✅ Custom MapperConfiguration support
- ✅ IMapper instance support
- ✅ MapTo collection extension

---

## Test Coverage

`dotnet test Mapsicle.sln -c Release` runs all of it, including the allocation budgets.

| Package                    |   Tests | What it covers                                  |
| :------------------------- | ------: | :---------------------------------------------- |
| Mapsicle                   |     284 | Core, plus regression, load, fault and untrusted input |
| Mapsicle.NamingConventions |      55 | Naming conventions                              |
| Mapsicle.Fluent            |      39 | Fluent configuration and profiles               |
| Mapsicle.Validation        |      27 | FluentValidation integration                    |
| Mapsicle.Json              |      26 | JSON serialization                              |
| Mapsicle.Audit             |      26 | Change tracking                                 |
| Mapsicle.Dapper            |      25 | Dapper integration                              |
| Mapsicle.DataAnnotations   |      24 | DataAnnotations validation                      |
| Mapsicle.AspNetCore        |      23 | ASP.NET Core helpers                            |
| Mapsicle.Serilog           |      22 | Serilog logging                                 |
| Mapsicle.Caching           |      21 | Caching integration                             |
| Mapsicle.EntityFramework   |      19 | EF Core ProjectTo                               |
| Mapsicle.Performance       |       8 | Allocation budgets on warm paths                |
| **Total**                  | **599** |                                                 |

Four of those suites exist because a passing test count on its own says very little:

- **`IssueRegressionTests`** carries one test per fixed defect, named by issue number. Reverted
  against the pre-fix source, 19 of its 28 fail. The 9 that pass are the controls, and they are
  supposed to pass either way.
- **`UntrustedInputTests`** pins the security statements in this README, so a change to any of
  them fails the build rather than quietly making the documentation wrong.
- **`FaultInjectionTests`** covers what happens when a mapping fails: which exception surfaces,
  whether it is wrapped, whether the destination is left half-written, and whether a failure
  poisons the cache for later calls.
- **`LoadTests`** verifies every mapping against the input that produced it, because the failure a
  shared compiled delegate produces under concurrency is a wrong answer rather than an exception.

Allocation budgets run under `dotnet test` rather than only in a benchmark, so a change that
starts boxing a value or allocating a closure on a warm path fails CI instead of being noticed in a
profiler later.

---

## Project Structure

```
Mapsicle/
├── src/
│   ├── Mapsicle/                    # Core - zero config
│   ├── Mapsicle.Fluent/             # Fluent + DI + Profiles
│   ├── Mapsicle.EntityFramework/    # EF Core ProjectTo
│   ├── Mapsicle.Validation/         # FluentValidation integration
│   ├── Mapsicle.NamingConventions/  # Naming convention support
│   ├── Mapsicle.Serilog/            # Serilog structured logging
│   ├── Mapsicle.Dapper/             # Dapper integration
│   ├── Mapsicle.Json/               # JSON serialization
│   ├── Mapsicle.AspNetCore/         # ASP.NET Core Minimal API
│   ├── Mapsicle.Caching/            # Memory/Distributed caching
│   ├── Mapsicle.Audit/              # Change tracking/diff
│   └── Mapsicle.DataAnnotations/    # DataAnnotations validation
├── tests/
│   ├── Mapsicle.Tests/
│   ├── Mapsicle.Fluent.Tests/
│   ├── Mapsicle.EntityFramework.Tests/
│   ├── Mapsicle.Validation.Tests/
│   ├── Mapsicle.NamingConventions.Tests/
│   ├── Mapsicle.Serilog.Tests/
│   ├── Mapsicle.Dapper.Tests/
│   ├── Mapsicle.Json.Tests/
│   ├── Mapsicle.AspNetCore.Tests/
│   ├── Mapsicle.Caching.Tests/
│   ├── Mapsicle.Audit.Tests/
│   ├── Mapsicle.DataAnnotations.Tests/
│   └── Mapsicle.Benchmarks/
└── examples/
    └── Mapsicle.Examples/           # Working examples for all packages
```

### Run Examples

```bash
dotnet run --project examples/Mapsicle.Examples
```

---

## Contributing

PRs welcome. Areas for contribution:
- Performance optimizations
- Additional type coercion scenarios
- Documentation improvements

---

## License

MIT License © [Arnel Isiderio Robles](https://github.com/arnelirobles)

---

**Stop configuring. Start mapping.**

*Free forever. Zero dependencies. Pure performance.*
