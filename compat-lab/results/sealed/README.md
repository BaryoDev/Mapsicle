# The sealed group

The keeper drew these projects, kept their names from the builders, and moved each one once, with commit
`e540896` (`3.0.0-lab.30`), the version `results/open` was measured with. This is the final run of
that version. `DRAW-RULE.md` says how the projects were chosen and what passing means.

| Group | Moved | Passed |
| :---- | ----: | -----: |
| Headline: the first 150 green projects, up to position 429 | 150 | 143 |
| Green projects after that | 51 | 45 |
| Partly green, up to position 429 | 110 | 99 |
| Partly green after that | 33 | 30 |

With every map broken on purpose, 64 of the 143 and 13 of the 45 noticed. For the others a pass does not
show that the mapping is right. Every failure is in `summary.json`.

What to know about the 27 failures:

- 25 are refusals. The command says what it would not do, and why.
- `mvbordogna/trident` reads `PropertyMap.SourceMember` in code of its own. It is on AutoMapper 10.1.1, and
  the property changed in 12. The drop-in answers as 12 and 14 do. What its maps give is the same.
- `hungnvse150584/STEMPEDE-backend` also fails with a move that changes nothing, so the lab is the cause.
  It counts as a failure all the same.

What is not perfect, or cannot be checked yet:

- One of the 150, `sasirven/SFJJ-TarotScoreur`, has the same commit as a project in the open list, under
  another name. So 149 were unseen. Duplicates had been removed by name only.
- The salt is not published yet. The commitment also covers the 300 sealed projects that nobody has opened,
  which stay sealed for a later version. Until those are out too, nobody else can check that the list
  did not change. The search queries are held back for the same reason, because they would give away
  most of the 300.
