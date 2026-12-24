# How the public projects are chosen

Written on 24 December 2026, before any compatibility code existed. A change after that date is
listed at the bottom with its reason. The draw is made by a keeper who does not write the drop-in
or the migration command.

## The frame

A repository is in the frame when all of these hold:

1. It is public on GitHub, is not a fork, and is under 300 MB.
2. A project or central version file declares a `PackageReference` or `PackageVersion` for
   `AutoMapper`, or for `AutoMapper.Extensions.Microsoft.DependencyInjection`, and the version is
   at least 9.0.0 and below 15.0.0.
3. It has at least one test project, meaning one that references `Microsoft.NET.Test.Sdk`.
4. That test project targets `netcoreapp3.1`, `net5.0` or later. A project that only targets .NET
   Framework cannot run on Linux.
5. It is not AutoMapper, an AutoMapper extension, a fork of it under another name, or Mapsicle.
6. At most two repositories per owner, so one course author cannot fill the list.

Stars, size, age and how a project uses AutoMapper play no part. GitHub search returns at most
1,000 results per query, so the search is split by file size and by version string until each part
is under that limit or exhausted, and the queries used are recorded.

## The draw

1. The keeper lists the frame, records the default branch commit of each repository, and shuffles
   the list with a random seed the builders do not see.
2. Working down the shuffled list, every third candidate goes to the sealed list and the other two
   to the open list, until the open list holds at least 1,400 and the sealed list at least 700.
3. The open list is published in `compat-lab/open/candidates.json`.
4. The sealed list stays outside the builders' workspace. Its SHA-256, taken over the list plus a
   secret salt, is published in `compat-lab/sealed/COMMITMENT.md` before work starts, so the list
   cannot be changed later without that showing. The salt and the list are published with the
   final result.

## Which candidates count

Each candidate is built and tested as it is, twice, before anything is changed. It is then one of:

- **green**: it builds, at least one test passes, none fails, both runs agree, and AutoMapper is in
  the dependency closure of at least one test project that ran. These are the projects the headline
  number counts.
- **partly green**: the same, but some tests fail beforehand, usually because they want a database
  or a network. Counted and reported on its own line, never mixed into the headline.
- **not usable**: it did not restore, did not build, ran no tests, or its two runs disagreed. Listed
  with the reason.

## What passing means

The move is made by the published command with no hand edits. The project passes when it still
builds and every test that passed in both runs beforehand passes afterwards. A test that has
disappeared counts as a failure. A project the command refuses to move counts as a failure.

The sandbox has no network during build and test, so a project that needs one is not usable or is
partly green.

## Order and stopping

Candidates are taken in list order. Nobody may skip one because it looks hard. The open group stops
at 350 green projects and the sealed group at 150 or more, or when a list runs out, in which case
the real number is published.

## The sealed group

It is run rarely. Builders are told totals only: how many were green, how many passed, and nothing
that identifies a project or an error. On the final run every project and every failure is
published. No change to the drop-in or the command may follow the final run and still be reported
under it.

## Changes to this rule

- 24 December 2026, before the first batch was drawn. About 160,000 project files mention
  AutoMapper, and reading all of them through GitHub's search limit would take many hours. The
  keeper splits the whole range into about 600 file size slices, puts the slices in random order,
  and reads each one it reaches to its end until the frame is large enough. So the frame is a random
  sample of the eligible projects GitHub's search can see, not all of them.
- The queries and counts are published with the final result rather than before it, because the
  queries plus the open list would let someone work out most of the sealed list.
- 24 December 2026, three clarifications, made after seeing the first 50 open baselines and before
  any sealed one. None changes the draw or what passing means.
  1. A project whose tests pass, but where no test project that ran has AutoMapper in its
     dependency closure, is **not usable**. The rule said what green needs and did not say where
     such a project goes.
  2. When one of several test projects hangs or crashes, it is set aside and named in the results,
     and the project is **partly green** at best. When it is the only one, the project is not usable.
  3. A project that restores more packages while it builds, as Azure Functions projects do, is
     **not usable**. The build has no network, and the read-only package mirror stays off for it.
- 24 December 2026, after the final run of `e540896` and before the next sealed run. 300 sealed projects
  were never opened. They are the sealed group for a later version, under the same rules, until they run
  out. A project whose commit is also in the open list, or in the part of the sealed list that was
  opened, is left out and counted, because the builders may have seen it under another name. The first
  draw removed duplicates by name only.
- 24 December 2026, before the first move of the second sealed run, of 3.0.0-lab.31 (`8a84350`). When
  this was written the only known count was the size of the group: 297 of the 300, because 3 are exact
  copies. The headline counts every green project in the group. There is no stop, and the real number
  is published, also when it is below 150. Partly green projects stay on their own line. The result is
  reported next to the first sealed run of 150 and never added to it or put in its place. A failure
  stays a failure, also when a recheck shows that the test fails at random.
