# Probe

Do a project's own maps give the same results after the move? Its tests may not say, because many of them
never map anything. The probe asks the maps directly.

For a project of the open list that the lab already built, inside the lab's sandbox:

1. The project is built as it is and after the move. When the two differ it is also built with the genuine
   AutoMapper 14.0.0, which settles whether the difference is AutoMapper's own or the drop-in's.
2. A small runner (`runner/`) is put in each output folder. It finds the project's profiles, its `[AutoMap]`
   types and every method that configures a mapper in code, and builds those configurations.
3. For every map it makes objects from a fixed seed, maps each to a new object, onto an existing one, through
   `ProjectTo` over a list, as a list, and with items in the context, and writes down every value, its type, and which objects are the
   ones it was given. A failure is written down as its type and message.
4. The results are compared, map by map.

```bash
compat-lab/setup.sh                                                                      # once per machine, as root
compat-lab/pack.sh /tmp/feed 3.0.0-lab.1                                                 # the drop-in and the command
python3 compat-lab/probe/tests/test_compare.py
python3 compat-lab/probe/tests/test_kept_moves.py
python3 compat-lab/probe/tests/test_mover.py
python3 compat-lab/probe/tests/test_faults.py
python3 compat-lab/probe/tests/test_probe.py /tmp/feed 3.0.0-lab.1                       # proves the probe, 8 to 16 minutes
python3 compat-lab/probe/probe.py run --feed /tmp/feed --package-version 3.0.0-lab.1     # carries on where it stopped
python3 compat-lab/probe/probe.py run --feed /tmp/feed --package-version 3.0.0-lab.1 --apps
python3 compat-lab/probe/probe.py summary
```

`--apps` is a second pass, after the first. It builds applications that hold maps no test project builds, for
the projects where the first pass found fewer profiles than the source has, or no map at all. Its results are
kept apart, under the same name with `-apps` after it, and `summary --results open-apps` counts them.

The builds are kept in the lab's scratch folder. `again` maps with them once more, with whichever drop-in the
feed holds, and builds nothing. `again --noop` compares each project's own build with itself.

## Several machines

Each takes a slice of `open/candidates.json`, by position, and writes to a folder of its own. The projects to
probe are the green and partly green ones in `results/open/baseline.jsonl`, so use a commit where the lab has
been over the slice. Two workers suit 4 cores. For the first 450 positions:

```bash
compat-lab/setup.sh
compat-lab/pack.sh /tmp/feed 3.0.0-lab.1
python3 compat-lab/probe/probe.py run --feed /tmp/feed --package-version 3.0.0-lab.1 \
    --start 0 --count 450 --workers 2 --results part-0
python3 compat-lab/probe/probe.py run --feed /tmp/feed --package-version 3.0.0-lab.1 \
    --start 0 --count 450 --workers 2 --results part-0 --apps
```

The sealed projects that a final run has opened are probed the same way, with
`--baselines compat-lab/results/sealed --list compat-lab/results/sealed/baseline.jsonl`.

The next machine takes `--start 450 --count 450 --results part-450`. All must pack the same commit. Bring
the folders `probe/results/part-*` together in one checkout, then:

```bash
cd compat-lab/probe
python3 probe.py merge --results open part-0 part-450 part-900 part-1350
python3 probe.py merge --results open-apps part-0-apps part-450-apps part-900-apps part-1350-apps
python3 probe.py summary
python3 probe.py summary --results open-apps
```

`again` compares the kept builds once more, with another drop-in or a newer probe. A kept build still needs the
packages in the shared folder. When one is gone the build cannot start, and the project's line begins with how
many maps are missing. Set its record in `probe-kept` aside then, take its line out of the results, and use `run`.
Start one `probe.py` at a time, because each builds the runner into the same folder.

`merge` keeps the first answer for a project probed twice, and stops with an error when the answers differ.

## What a verdict means

| Verdict | Meaning |
| :-- | :-- |
| identical | Every case that could be compared gives the same result as the project's own version |
| different | The result is neither that of the project's own version nor that of 14.0.0. This is the drop-in's fault |
| different as in 14 | It differs from the project's own version, and the result is the one 14.0.0 gives, apart from error messages and the narrow space before AM and PM, which a newer .NET writes in another way |
| different, no 14 to compare with | It differs, and 14.0.0 has no result for the case |
| not comparable | With the reason. None is left out of the totals |

The project's own build runs twice. A value that is not the same in both, such as a new Guid or the time, is
left out, and the rest of that result is still compared. It must still be there after the move: zero, nothing,
or what an existing object held before is a difference. `casesWithChangingValues` counts those cases, and
`whyCasesWereNotCompared` gives the reason for every case with no verdict.

Where the migration command leaves a project alone, for example because another package needs AutoMapper, or where
the result does not restore, the reference in the project files is replaced as text. `movedAsText` in the
project's line then says what was wrong with the command's own move. Such a line is about the mapping only, and
does not say that the project can move.

A case gets 40 seconds. A map that takes them up twice is given up in that build: its other cases are left out,
the run goes on with the next map, and `doesNotComeBack` names the builds it happened in. A case that comes back
in neither build is the same result. One that comes back everywhere but after the move is a difference.

Each value is judged on its own: it has to be the one of the project's own version or the one of 14.0.0. The two
can run on different .NET versions, which write the same time or error in different words. When only one of the
project's version and the drop-in throws, the whole result has to be that of 14.0.0. The example kept for a
difference shows the values that are neither.

Version 14 only runs on .NET 8. An older project is raised to `net8.0` for this one build, and its line says
so. Where 14.0.0 still cannot be restored or compiled, its file replaces the older one in the project's own
build, and the line says `swapped in`. Code built for version 9 or 10 often cannot run with it.

## Does it notice a wrong mapper?

```bash
python3 compat-lab/probe/faults.py control-faults --workers 2
```

`faults.py` builds the drop-in with faults a mapper could have, such as a list that loses its last item, and
runs the kept projects with one fault on at a time. The drop-in itself says which maps a fault applies to, so
a fault no map is exposed to is reported as that, and not as missed. `results/control-faults/faults.json` has
the numbers and every map that was exposed and not noticed. A missed map is not always a blind spot. When
AutoMapper itself throws for every source there is nothing to compare, and the line says so, and sometimes the
changed rule gives the same result, as when a dropped member would have been false anyway.

## What it does not show

- Dependencies of resolvers, converters and profiles are stand-ins that always give the same answer. Nothing
  is registered as the application would.
- `ProjectTo` runs over a list in memory. A database provider may accept one expression and refuse another
  that gives the same result here.
- Only assemblies that a test project builds are looked at. `profilesInSource` counts the classes in the
  source text that derive from `Profile`, to compare with the number found.
- A member that the project's own code reads from a fixed set of words, such as `"in-use"`, gets other words
  here, so only what that code does with an unknown word is seen.
- A read-only collection over a private list stays empty, so a list, null or nested map that goes wrong only
  behind one is not seen. That was the reason for about 45 of 148 missed faults that were looked at.
- A map whose control throws for every source but null proves little, so those are counted apart.
- A configuration made with `new MapperConfigurationExpression()` inside other code is not found.
