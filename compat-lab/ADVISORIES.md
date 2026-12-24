# The three AutoMapper advisories

Read on 24 December 2026 from the GitHub Advisory Database
(`github/advisory-database`, `advisories/github-reviewed/2026/`). All three are high severity, scored
`CVSS:3.1/AV:N/AC:L/PR:N/UI:N/S:U/C:N/I:N/A:H`, class CWE-674 (uncontrolled recursion). In all three the result
is a `StackOverflowException`, which .NET does not let a program catch, so the whole process ends.

No release of AutoMapper 14 or earlier is fixed. The affected range starts at 0 and the fixes are in 15.1.x and
16.x, which are under the newer licence.

## GHSA-rvv3-g6hj-g44x, CVE-2026-32933, published 13 March 2026

Affected: below 15.1.1, and 16.0.0 up to 16.1.1. Fixed in 15.1.1 and 16.1.1.

A type with a member of its own type, or one that leads back to it, is mapped by one nested call per level
with no default limit. The advisory puts the crash at about 25,000 levels or more. Its proof of concept is
`class Circular { public Circular Self { get; set; } }` mapped to itself, 30,000 deep. It recommends a default
`MaxDepth` of 32 or 64 that can be raised. The fix that shipped is a default `MaxDepth` of 64 on
self-referential maps, going by the later advisory.

In AutoMapper 14 a member below an explicit `MaxDepth` is left null with no exception. If the default limit
works the same way, the fix trades the crash for silent data loss below level 64. AutoMapper 15 and later were
not run here, so that is a reading of the advisory and not a measurement.

## GHSA-6vhm-j9h7-f9gh, CVE-2026-128082, published 13 November 2026

Affected: below 15.1.4, and 16.0.0 up to 16.3.0. Fixed in 15.1.4 and 16.3.0.

`MaxDepth`, explicit or default, was not enforced when the recursion runs through constructor parameters,
because the depth was counted only after the destination had been created. Affected: destinations built through
constructor parameters, including positional records; both an explicit `MaxDepth(n)` and the default 64; and
`ConstructUsing` that maps through `context.Mapper`. The advisory reports that `MaxDepth(10)` let a 100 level
chain through whole, and that on a 1 MB stack the process died between 1,000 and 2,000 levels. Its proof of
concept maps `CircularClass`, which has only a constructor taking its own type, to itself with `MaxDepth(10)`,
30,000 deep.

## GHSA-gpwp-5797-mjff, CVE-2026-128081, published 13 November 2026

Affected: below 15.1.4, and 16.0.0 up to 16.3.0. Fixed in 15.1.4 and 16.3.0.

Four more ways around `MaxDepth`:

- derived maps (`Include`, `IncludeBase`) did not inherit the base map's limit, nor the default one;
- members typed `object` or as an interface are not seen as self-referential, so the default never applied;
- nested `Dictionary<string, object>` and `ExpandoObject` sources mapped onto typed destinations had no depth
  count at all, and `MaxDepth` had no effect;
- `ConvertUsing` that calls `context.Mapper.Map` ignored it.

It gives no code. It says a few thousand levels are enough on a 1 MB stack. The fix makes derived maps inherit
the limit, and makes every runtime map call check the stack and throw a catchable
`InsufficientExecutionStackException`.

## What is run here

`tests/Mapsicle.Compat.Advisories` runs one case in one process. `compat-lab/advisories.py` runs all of them
against AutoMapper 14.0.0, whose advisories are public, and the drop-in, and writes
`compat-lab/results/advisories.json`.

- The two printed proofs of concept are used as printed. The paths the third advisory names have no printed
  code, so the program has one case for each, named after the CVE.
- More cases follow the same recursion elsewhere: plain properties, a class and a record built through a
  constructor, a list of children, a dictionary of children, mapping onto an existing object, a value
  resolver, a self reference and `ProjectTo`.
- Each runs at 30,000 and 1,000,000 levels on three stacks: the main thread, 1 MB, which is the Windows default
  and the size the advisories quote, and 256 KB. The size of the main stack is recorded with the result; it
  was 8 MB here.
- Each case also runs at 5 levels first. A library that fails there does not support the shape, and its deep
  runs are left out rather than counted as crashes or data loss.
- Every level of the result is read back and its values compared. "Survived" and "kept the data" are separate
  answers.
- Two cases set `MaxDepth(10)`. Stopping at 10 is right there, and mapping everything means the limit was
  ignored.
- `ProjectTo` builds a query of a fixed shape, so how deep the data goes cannot change how deep it recurses.
  AutoMapper 14 expands a recursive member no times by default. Stopping after one level is right there.

## What came out

Linux x64, net10.0, 24 December 2026, 111 runs each.

| | AutoMapper 14.0.0 | Drop-in |
|---|---|---|
| Process ended by a stack overflow | 102 | 0 |
| Threw `MappingTooDeepException`, which can be caught | 0 | 91 |
| Returned less than the source held, without saying so | 0 | 0 |
| Kept everything (the self reference; for the drop-in also 11 cases of 30,000 levels on 8 MB) | 3 | 14 |
| Stopped where the configuration says to (`ProjectTo`) | 6 | 6 |

The drop-in refuses a graph that does not fit on the stack. It does not map it. The deepest graph each mapped
in full, to within 3 percent, from `results/deepest.json`:

| Case | AutoMapper 14, 256 KB | Drop-in, 256 KB | AutoMapper 14, 1 MB | Drop-in, 1 MB | AutoMapper 14, 8 MB | Drop-in, 8 MB |
|---|---|---|---|---|---|---|
| property | 794 | 560 | 3,226 | 3,988 | 25,783 | 36,563 |
| constructor-record | 648 | 458 | 2,757 | 3,343 | 22,502 | 30,002 |
| collection | 604 | 326 | 2,464 | 2,347 | 19,689 | 21,095 |
| CVE-2026-128081-dictionary-source | 450 | 275 | 1,937 | 1,996 | 15,705 | 18,283 |
| value-resolver | 750 | 487 | 3,050 | 3,519 | 24,845 | 31,876 |

It keeps some stack in reserve to be able to refuse, so on a small stack it stops earlier than AutoMapper 14
crashes. A graph between the two numbers maps under AutoMapper 14 and throws under the drop-in.

In the two cases that set `MaxDepth(10)` neither library stops at 10. AutoMapper 14 ignores the limit there, which
is what the advisories describe, and the drop-in behaves as 14 does until the stack check refuses.
