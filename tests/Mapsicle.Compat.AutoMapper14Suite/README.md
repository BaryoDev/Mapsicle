# AutoMapper 14.0.0's own tests

The files under `upstream/` are the tests of [AutoMapper](https://github.com/AutoMapper/AutoMapper) at tag
`v14.0.0` (commit `bf76a5819e1bad7af7db5382bf0f3a0178048a15`), the last release under the MIT licence. Their
copyright belongs to Jimmy Bogard and the AutoMapper contributors, and the licence is in `LICENSE.txt`. They
are test code: nothing here is packed or shipped.

They are here to answer one question with a number: how much of what AutoMapper 14 promises itself does the
drop-in keep?

| Folder here | Folder at the tag |
|---|---|
| `upstream/UnitTests` | `src/UnitTests` |
| `upstream/DI.Tests` | `src/AutoMapper.DI.Tests` |
| `upstream/IntegrationTests` | `src/IntegrationTests` |

## Unmodified, and checked

All 411 `.cs` files are byte for byte the files at the tag. `upstream.sha256` lists their hashes and the
score script refuses to run if one differs. Not copied: the three project files, `App.config` and
`ClassDiagram1.cd`. The project files here are ours.

One file is replaced at build time rather than edited, from `overrides/`:

| Replaced | Why | What changed |
|---|---|---|
| `IntegrationTests/IntegrationTest.cs` | It opens SQL Server LocalDB, which exists only on Windows. | `LocalDbContext` opens SQLite in memory, and each test's initializer starts a new database instead of deleting the old one. Identifiers are written `[Name]`, as SQL Server writes them, because seven tests read the SQL text. SQLite accepts that quoting. No test body, model, map or assertion is touched. |

SQLite is not SQL Server, so a passing test here says the projection translates and returns the right
rows on SQLite. It says nothing about SQL Server's own translation.

What differs from upstream's build: the target is `net10.0` rather than `net9.0`, the test SDK and xunit are
newer, and warnings are not errors.

## Running it

```bash
python3 compat-lab/suite-score.py                # the genuine package, then the drop-in, then the score
python3 compat-lab/suite-score.py --control-only # the genuine package alone
python3 compat-lab/suite-score.py --check        # what CI runs
```

By hand, `-p:Mapper=AutoMapper14` picks the NuGet package AutoMapper 14.0.0, which is the control. Without it
the project references `src/Mapsicle.Compat`. The control package has published advisories, so it exists only
in this folder's own `Directory.Packages.props`, is referenced only when the property is set, and these
projects are not in `Mapsicle.sln`. That is also why `dotnet format` and the default `dotnet test` do not see
them.

## How the score is counted

- The control decides which tests count. A test the genuine package fails here is not the drop-in's failure.
- A test that does not compile against the drop-in counts as failed. The files are listed in
  `does-not-compile.txt` when there are any; `--find-exclusions` rebuilds that list.
- A test that never ran, because the process died, counts as failed.
- Every failure needs a reason in `KNOWN-FAILURES.md`, and the totals may not drop below `floor.json`.
- A missing, empty, truncated or resultless trx ends the script with no score.

## Tests that reach past the ordinary API

No test needs `InternalsVisibleTo`: everything compiles against the public surface of the shipped package. But
AutoMapper has public types in `AutoMapper.Internal` and `AutoMapper.Execution` that its own documentation
treats as private, and some tests use them:

- `UnitTests/AutoMapperSpecBase.cs`, the base class of most tests, needs `IGlobalConfiguration`, `TypeMap`,
  `PropertyMap`, `ProfileMap` and the `Internal()` extension methods. A library without those cannot run the
  suite at all.
- `UnitTests/Internal/*`, `UnitTests/TypeExtensionsTests.cs` and `UnitTests/Mappers/TypeHelperTests.cs` test
  helper classes directly.
- `ArraysAndLists.cs`, `MapToAttributeTest.cs`, `ConfigurationFeatureTest.cs`,
  `MappingExpressionFeatureWithReverseTest.cs`, `MappingExpressionFeatureWithoutReverseTest.cs`,
  `Bug/TypeMapIncludeBaseTypes.cs`, `Mappers/CustomMapperTests.cs` and `Projection/ProjectionMappers.cs`, all
  under `UnitTests`, implement or call engine interfaces such as `IObjectMapper` and `IProjectionMapper`.

## Scoring another library

`--against MagicMapper --find-exclusions` runs the same score against a package listed in
`Directory.Packages.props`. It works for packages that keep the `AutoMapper` namespace. EFMapper and
PanoramicData.Mapper do not, so none of these files compile against them as they stand, and no score is given
for either.
