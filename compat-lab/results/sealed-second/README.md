# The second sealed group

The 300 sealed projects the first final run did not open, minus 3 exact copies. The keeper moved each one
once, with commit `8a84350` (`3.0.0-lab.31`), drop-in and command. This is the final run of that version.
`DRAW-RULE.md` says what counts, and it was written before the first move.

| Group | Moved | Passed |
| :---- | ----: | -----: |
| Headline: every green project of the 297 | 106 | 94 |
| Partly green | 68 | 59 |

That is 89 of 100 green projects, where the first sealed group had 95. With every map broken on purpose, 35 of
the 94 noticed. For the others a pass does not show that the mapping is right.

The 21 failures, all in `summary.json`:

- 18 are refusals: 14 need another package that needs AutoMapper itself, 3 use EPPlus, 1 references AutoMapper
  as a file. The command says what it would not do, and why.
- `infoshareacademy/jcszr10-ekipa-siszarp` does not compile: **a fault in the drop-in**. It writes
  `var action = provider.AssertConfigurationIsValid;`. The drop-in had overloads of that name for code from
  versions 9 and 10, and C# before 13 then cannot choose a type for `action`. Fixed after this run: with
  `3.0.0-lab.32` it moves and its 63 tests pass (`after/jcszr10-lab32-move.jsonl`). It stays a failure here.
- `Letterbook/Letterbook` has tests that fail at random. They wait for a message, and no map runs while they
  wait. In 40 runs each, those of `Letterbook.Workers.Tests` failed 10 times without the move and 12 times with
  it, the one that failed here once and twice (`after/letterbook-40-runs.json`). The keeper's 25 runs had not
  shown that. It counts as a failure all the same.
- `amchauhan1791/bambook_assignment` failed one test once. It did not fail again in 10 runs with the move or
  10 without it. It counts as a failure all the same.

No sealed project is unopened now. `compat-lab/sealed` has the full list, the queries and the slices. The salt
that belongs to the commitment is not published yet, so nobody else can check the list against it until it is.
A later version can be measured on these projects again, but not as a hidden result.

`tests/` has the names of the tests that passed in both runs before the move. Text shaped like a key is
replaced by `(key masked)` there, because some test names hold one.
