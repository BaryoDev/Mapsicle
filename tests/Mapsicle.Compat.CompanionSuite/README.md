# The tests of the packages made for AutoMapper

Some packages extend AutoMapper and depend on it, so a project that uses one cannot leave AutoMapper without
it. `Mapsicle.Compat` contains the ones listed here. The files under `upstream/` are their own tests, at the
last release made for AutoMapper 14, and they answer the same question as `Mapsicle.Compat.AutoMapper14Suite`:
how much of what the package promises itself does the drop-in keep? They are test code: nothing here is
packed or shipped.

| Folder here | Tests of | Folder in its repository |
|---|---|---|
| `upstream/EnumMapping` | [AutoMapper.Extensions.EnumMapping](https://github.com/AutoMapper/AutoMapper.Extensions.EnumMapping) 4.1.0, commit `f4760a50e2fe5cc8fb8e7cdd1a06fe9fffd662a8` | `src/AutoMapper.Extensions.EnumMapping.Tests` |
| `upstream/ExpressionMapping` | [AutoMapper.Extensions.ExpressionMapping](https://github.com/AutoMapper/AutoMapper.Extensions.ExpressionMapping) 8.0.0, commit `b8b4900d4331d2bb42487484621b42649094fcc4` | `tests/AutoMapper.Extensions.ExpressionMapping.UnitTests` |
| `upstream/Collection` | [AutoMapper.Collection](https://github.com/AutoMapper/AutoMapper.Collection) 11.0.0, commit `eafbf005becf73f989e1b1c0d52e8699439f837c` | `src/AutoMapper.Collection.Tests` |

Each folder has the licence of its package in `LICENSE.txt`, all MIT.

The `.cs` files are byte for byte the ones at that commit. `upstream.sha256` lists their hashes and the score
script refuses to run if one differs. The project files are ours, target `net10.0`, and use newer versions of
the test SDK and xunit. The language is C# 13, the newest when the tests were written: ExpressionMapping 8.0.0 does not
support `Contains` on an array as C# 14 compiles it, and neither does the drop-in.

## Running it

```bash
python3 compat-lab/suite-score.py --suite companions                # the genuine packages, then the drop-in
python3 compat-lab/suite-score.py --suite companions --control-only # the genuine packages alone
python3 compat-lab/suite-score.py --suite companions --check        # what CI runs
```

By hand, `-p:Mapper=AutoMapper14` picks the genuine package on the genuine AutoMapper 14.0.0, which is the
control. Without it the project references `src/Mapsicle.Compat` and nothing else. How the score is counted
is in the README of `Mapsicle.Compat.AutoMapper14Suite`, and is the same here.
