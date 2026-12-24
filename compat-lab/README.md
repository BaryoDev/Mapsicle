# compat-lab

Takes a list of public projects, runs each project's own tests twice as they are, applies the migration
command, and runs them again. How projects are chosen and what counts as passing is in `DRAW-RULE.md`.

## Set up a machine

Ubuntu 24.04, x86-64, root. Everything else is installed by the script, which ends by proving that the
sandbox holds on this machine. Do not run projects on a machine where it fails.

```bash
compat-lab/setup.sh                                      # when you are root already
sudo --preserve-env=HTTPS_PROXY compat-lab/setup.sh      # otherwise
```

Plain `sudo` clears `HTTPS_PROXY`. The proof needs it to know which port a project must not reach, and stops
with a message when it is missing.

## Run

```bash
# 1. Before the move. Carries on where it stopped. Two workers suit 4 cores.
python3 compat-lab/run.py baseline --list compat-lab/open/candidates.json --workers 2 --stop-at-green 350

# 2. Pack the drop-in, the core and the command into a folder, under a version that was never published.
compat-lab/pack.sh /tmp/feed 3.0.0-lab.1

# 3. After the move.
python3 compat-lab/run.py move --tool /tmp/feed/Mapsicle.Migrate.3.0.0-lab.1.nupkg --feed /tmp/feed \
    --package-version 3.0.0-lab.1

# 4. Counts and every failure, in results/open/summary.json.
python3 compat-lab/run.py summary
```

`--results <folder>` puts results elsewhere, which is how the sealed list is run: give `--list` and
`--results` folders outside the repository, and `summary --totals-only` prints counts that name no project
and no error. `--label <name>` keeps the results of one version of the command apart from another's.
`--retry <regex>` forgets projects that failed for a matching reason and tries them again.

Several machines can share the list. Each takes `--start <position> --count <n>`, and
`run.py merge <folder> ...` joins their result folders. It says so when two machines disagree about a project.

With a new version of the drop-in or the command, `move` tries again what failed, and `--resample <n>` also
repeats the passes that were checked longest ago. `move.jsonl` keeps the answer for every version tried, with
the commits it was built from. The summary counts the newest one and names any project that used to pass.
`--resample` picks from the slice given by `--start` and `--count`.

The headline in the summary counts the first 350 green projects in list order, as DRAW-RULE.md says, and the
partly green ones up to the same position. What was tested past it is under `extra green` and `extra partly
green`. `--stop-at-green` changes the number.

`run.py recheck --tool <package> --feed <folder> --package-version <v>` looks for the cause when a move failed
only because tests that passed now fail. It runs the tests of the original 10 more times, and those of the
moved project 10 more times, and writes `recheck.jsonl` with how often each test failed in both. A test the
original also failed at least once is marked "also fails without the move". One that failed only in the moved
project is marked "only fails after the move", and one that failed in none of the 20 runs "did not fail again".
The project gets the first cause only when all its failing tests do. The summary shows it next to the
failure. The move stays a failure in every total, also when a later try passes: a test that fails at random
without the move also passes at random after it. Run it before `move` tries the failures again.

Raw logs, clones and packages are kept in `/var/tmp/compat-lab` (`COMPAT_LAB_SCRATCH` changes that). The
sandbox account must be able to walk to it, so it cannot be under a private folder such as `/root`. The same
goes for a folder given as `--mover-dir`. The checkout of this repository can be anywhere.

## Results

`results/open/baseline.jsonl` has one JSON object per project: status, reason, SDK, configuration, test
counts, seconds per step, and disk used. `results/open/tests/` has the exact names of the tests that passed
in both runs. `move.jsonl` has one object per moved project. Nothing is left out: a project that failed in
any way has a line saying where and why.

| Status | Meaning |
| :-- | :-- |
| green | Built, at least one test passes, none fails, both runs agree, AutoMapper is in a test project that ran |
| partly green | The same, but some tests fail, or one of several test projects hung or crashed |
| not usable | Everything else, with the reason |

A test project that does not build while others do is listed under `testProjectsNotBuilt`.

## What the lab changes, and what it does not

No file of a project is edited except by the migration command. These settings are the same before and after:

- The SDK is 8 when the project targets nothing newer, and 10 otherwise. If the project does not build
  with 8, 10 is tried. A pinned SDK that is not installed is replaced by mounting another `global.json`
  over the project's. The one that built it is used after the move too.
- net6.0, net7.0 and net9.0 tests run on their own runtime, unpacked from Microsoft's packages on nuget.org.
  netcoreapp3.1 and net5.0 cannot use Ubuntu 24.04's OpenSSL, so they roll forward to 6.0.
- `nuget.config` is replaced the same way, so nuget.org is the only feed. Package folders inside the
  repository are kept. A project that needs a private feed is not usable.
- Warnings do not fail the build, the package audit is off, and lock files are not enforced. The full list
  is `SETTINGS` in `lablib/project.py`.
- A test project with several target frameworks is run on its newest one.
- When a debug build only fails because it calls npm, a release build is tried.
- Symbolic links in a repository are checked out as plain files.

Some test names contain a generated value and differ on each run. Those tests are compared by how many
cases of the method passed.

## The sandbox

Building a project runs its code, and so does restoring it. All of it, and the migration command, runs in
bubblewrap under an account that owns nothing, with no network, a cleared environment, and a file system
that holds `/usr`, the SDKs and the project's own folder. Restore can also reach `lablib/mirror.py`, over a
unix socket. It answers reads of nuget.org packages and nothing else. Memory, processes, file size, disk
and time are limited, and everything is killed at the end.

A system call filter (`lablib/seccomp.py`) closes what namespaces leave open. The one that mattered here:
a network namespace does not cover vsock, so a project could have opened a socket to the hypervisor.

Cloning runs outside, with git only, hooks off, https only and no code from the project.

```bash
python3 compat-lab/tests/test_sandbox.py    # breaking out fails, and the same attempts work outside
python3 compat-lab/tests/test_pipeline.py   # bad moves are reported as bad, a no-op move passes
python3 compat-lab/tests/test_verdict.py    # reading and comparing test results
```

## Controls

A move that changes nothing must leave every project passing. A failure here is the lab's fault:

```bash
python3 compat-lab/run.py move --control --label noop --mover-dir compat-lab/tests/noop-mover \
    --mover "/usr/bin/python3.12 -I /mover/mover.py {path} {report}"
```

A passing project says little if its tests never map anything. `--sabotage` moves projects to a drop-in
whose maps always throw and counts how many projects notice. `pack.sh` makes that drop-in next to the real
one, with `-sabotage` after the version, by editing a copy of the source. It stops when it cannot find what
to edit. Results go to `sabotage.jsonl` and `testsNoticed` in the summary.
