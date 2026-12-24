#!/usr/bin/env python3
"""Runs public projects' own tests before and after the move. See README.md."""
import argparse
import datetime
import fcntl
import hashlib
import json
import os
import re
import shutil
import sys
import tempfile
import threading
import time
import traceback
import zipfile
from collections import Counter
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from lablib import mirror, paths, sandbox, source, toolchain, verdict  # noqa: E402
from lablib.project import Project, Unusable  # noqa: E402

GREEN, PARTLY, NOT_USABLE = "green", "partly green", "not usable"
SHARED_LIMIT = 8 * 1024 ** 3
START_FLOOR = 10 * 1024 ** 3


class Shared:
    """What all projects in this run use: the .NET folder, the mirror and the unpacked packages."""

    def __init__(self, feed=None):
        paths.prepare()
        paths.sweep()
        self.store = mirror.Store(paths.scratch("mirror"), feed)
        self.dotnet = toolchain.build(paths.scratch("dotnet"), self.store)
        self.store.settle()
        self.socket = paths.scratch("mirror-%d.sock" % os.getpid())
        self.server = mirror.start(self.socket, self.store)
        self.gate = threading.Condition()
        self.running, self.finished = 0, 0
        self.in_use = open(paths.scratch("mirror", "in-use"), "w")

    def enter(self):
        with self.gate:
            while shutil.disk_usage(paths.SCRATCH).free < START_FLOOR and self.running:
                self.gate.wait(30)
            if not self.running:
                self._trim_when_large()
                fcntl.flock(self.in_use, fcntl.LOCK_SH)
            self.running += 1

    def leave(self):
        with self.gate:
            self.running -= 1
            self.finished += 1
            if not self.running:
                fcntl.flock(self.in_use, fcntl.LOCK_UN)
            self.gate.notify_all()

    def pause_to_trim(self):
        """With several workers there is always one running, so now and then they wait for each other."""
        return self.finished % 10 == 0 and sandbox.folder_size(self.store.root) > SHARED_LIMIT

    def _trim_when_large(self):
        if self.finished % 5 or sandbox.folder_size(self.store.root) < SHARED_LIMIT:
            return
        try:
            fcntl.flock(self.in_use, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            return  # another run is using the packages
        self.store.drop_downloads(older_than=0)
        self.trim()
        fcntl.flock(self.in_use, fcntl.LOCK_UN)

    def used(self, libraries):
        for library in libraries:
            try:
                os.utime(os.path.join(self.store.shared, library))
            except OSError:
                pass

    def trim(self):
        """Removes the packages used longest ago. Only called when no project is running."""
        total = sandbox.folder_size(self.store.shared)
        versions = []
        for package in os.scandir(self.store.shared):
            if package.name.startswith("."):
                continue
            versions += [(v.stat().st_mtime, v.path) for v in os.scandir(package.path)]
        for _, path in sorted(versions):
            if total < SHARED_LIMIT * 0.7:
                break
            total -= sandbox.folder_size(path)
            shutil.rmtree(path, ignore_errors=True)

    def close(self):
        self.server.shutdown()
        self.server.server_close()
        self.in_use.close()
        os.unlink(self.socket)


class Results:
    """One JSON object per line, written as each project finishes, so a stopped run carries on."""

    def __init__(self, folder, name):
        os.makedirs(folder, exist_ok=True)
        self.folder, self.name, self.lock = folder, name, threading.Lock()
        self.path = os.path.join(folder, name + ".jsonl")

    def load(self):
        if not os.path.exists(self.path):
            return []
        with open(self.path) as lines:
            return [json.loads(line) for line in lines if line.strip()]

    def latest(self):
        """The newest answer for each project. A moves file also keeps the older ones, one per version tried."""
        return {(r["repo"], r["sha"]): r for r in self.load()}

    def add(self, record):
        with self.lock, open(self.path, "a") as sink:
            sink.write(json.dumps(record, sort_keys=False) + "\n")

    def drop(self, unwanted):
        kept = [r for r in self.load() if not unwanted(r)]
        with open(self.path + ".part", "w") as sink:
            sink.writelines(json.dumps(r) + "\n" for r in kept)
        os.rename(self.path + ".part", self.path)

    def names_file(self, record):
        return os.path.join(self.folder, "tests", record["repo"].replace("/", "__") + ".json")


def now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


class Attempt:
    """One project's folder, which is gone when the block ends. Its logs stay in the scratch folder."""

    def __init__(self, shared, record, kind):
        self.shared, self.record = shared, record
        self.logs = paths.scratch("logs", kind, record["repo"].replace("/", "__"))

    def __enter__(self):
        shutil.rmtree(self.logs, ignore_errors=True)
        os.makedirs(self.logs)
        self.root = tempfile.mkdtemp(prefix="p%d-" % os.getpid(), dir=paths.scratch("work"))
        self.project = Project(self.root, self.shared)
        return self.project

    def __exit__(self, *_):
        for name in os.listdir(self.project.host["logs"]):
            shutil.move(os.path.join(self.project.host["logs"], name), os.path.join(self.logs, name))
        shutil.rmtree(self.root, ignore_errors=True)


def fetch(project, record):
    started = time.monotonic()
    try:
        source.fetch(record, project.repo, paths.scratch("sources"))
    except source.SourceError as error:
        raise Unusable("fetch", "fetch: could not be cloned", str(error)[:300])
    project.seconds["fetch"] = round(time.monotonic() - started, 1)


# Reasons that another SDK or configuration could cure. The rest would only fail again.
WORTH_ANOTHER_TRY = re.compile(r"needs a newer sdk|: other|package conflict|build command|sdk package|npm|workload|letter case")
NEWER_COMPILER = re.compile(r"CS9\d{3}|CS8652|CS8773|CS8936|error (?:CS1002|CS1003|CS1026|CS1513|CS1525|RZ\d+)")


def get_built(shared, record, kind, attempts):
    """Tries the likeliest SDK first. Returns the open attempt that built, or raises the first failure."""
    first = None
    plans = None
    output = ""
    while plans is None or plans:
        attempt = Attempt(shared, record, kind)
        project = attempt.__enter__()
        output = ""
        try:
            fetch(project, record)
            tests = project.test_projects(record.get("testProjects", []))
            if not tests:
                raise Unusable("fetch", "fetch: no test project found")
            if plans is None:
                plans = [(sdk, "Debug") for sdk in project.choose_sdks(tests)]
            sdk, configuration = plans.pop(0)
            attempts.append("%s %s" % (sdk, configuration))
            project.prepare(tests, sdk)
            ready = project.restore(tests)
            shared.used(project.libraries)
            built, output, killed = project.build(ready, configuration)
            if not built:
                raise Unusable("build", *verdict.classify("build", output, killed))
            return attempt, project, tests, ready, built, output
        except Unusable as failure:
            attempt.__exit__()
            first = first or failure
            if "npm" in failure.reason and configuration == "Debug":
                # The web templates only call npm for a debug build.
                plans = [(sdk, "Release")] + plans
            curable = WORTH_ANOTHER_TRY.search(failure.reason) or (
                "does not compile" in failure.reason and NEWER_COMPILER.search(output))
            if not plans or not curable:
                raise first
        except BaseException:
            attempt.__exit__()
            raise


def baseline_one(shared, record, results):
    result = {"index": record["index"], "repo": record["repo"], "sha": record["sha"], "status": NOT_USABLE,
              "reason": "", "error": "", "finished": "", "attempts": []}
    started = time.monotonic()
    attempt = None
    try:
        attempt, project, tests, ready, built, output = get_built(shared, record, "baseline", result["attempts"])
        result.update(sdk=project.sdk, configuration=project.configuration, testProjectsFound=len(tests),
                      testProjectsBuilt=len(built))
        if len(built) < len(tests):
            done = {t["project"] for t in built}
            result["testProjectsNotBuilt"] = [t for t in tests if t not in done]
            result["notBuiltError"] = verdict.classify("build", output)[1]
        first, runs = project.test(built, "1")
        built = keep_finished(result, built, first, runs)
        result["testProjects"] = [{**{k: v for k, v in t.items() if k != "dropIn"}, **{k: runs[t["project"]][k] for k in ("passed", "failed", "skipped")}} for t in built]
        second, runs = project.test(built, "2")
        built = keep_finished(result, built, second, runs)
        if len(built) < len(result["testProjects"]):
            raise Unusable("test", "test: the two runs disagreed", result["testProjectsNotFinished"][-1])
        stable, varying, disagree = verdict.compare_runs(first, second)
        result["passedInBoth"] = sum(stable.values()) + sum(varying.values())
        if disagree:
            result["disagreed"] = disagree[:20]
            raise Unusable("test", "test: the two runs disagreed", "%d tests, first: %s" % (len(disagree), disagree[0]))
        if not any(t["autoMapper"] and t["passed"] + t["failed"] for t in result["testProjects"]):
            raise Unusable("test", "test: AutoMapper is not in any test project that ran")
        incomplete = first.count(verdict.FAILED) or result.get("testProjectsNotFinished")
        result["status"] = PARTLY if incomplete else GREEN
        write_names(results.names_file(record), stable, varying)
    except Unusable as failure:
        result["reason"], result["error"] = failure.reason, failure.error
    except Exception as error:
        traceback.print_exc()
        result["reason"], result["error"] = "harness: failed", "%s: %s" % (type(error).__name__, str(error)[:250])
    finally:
        if attempt is not None:
            result["seconds"] = project.seconds
            result["diskMB"] = sandbox.folder_size(project.root) // 1024 ** 2
            attempt.__exit__()
    result["seconds"] = {**result.get("seconds", {}), "total": round(time.monotonic() - started, 1)}
    result["finished"] = now()
    if result["status"] == NOT_USABLE:
        source.forget(record, paths.scratch("sources"))
    return result


def why_unfinished(run):
    if run["killed"]:
        return "stopped by the " + run["killed"]
    if run["summary"] not in ("Completed", "Failed", "no result file"):
        return "the run did not complete"
    if run["summary"] == "Failed" and not run["failed"]:
        return "the run failed without a failing test"
    if run["summary"] == "no result file" and run["exit"]:
        return "no result file"
    return ""


def keep_finished(result, built, tests, runs):
    """Sets aside a test project that hung or crashed, as one waiting for a database does.

    The rest can still be compared, but the project is partly green at best, because this one did not pass.
    """
    kept = []
    for item in built:
        run = runs[item["project"]]
        why = why_unfinished(run)
        if why:
            result.setdefault("testProjectsNotFinished", []).append(
                "%s: %s. %s" % (item["project"], why, run["line"]))
            tests.drop(item["project"])
        else:
            kept.append(item)
    result["counts"] = {k: tests.count(k) for k in (verdict.PASSED, verdict.FAILED, verdict.SKIPPED)}
    if not kept:
        windows = all("Windows desktop" in line for line in result["testProjectsNotFinished"])
        raise Unusable("test", "test: windows only" if windows else "test: no test project finished",
                       result["testProjectsNotFinished"][0][:300])
    if not tests.count(verdict.PASSED):
        line = next((r["line"] for r in runs.values() if r["line"]), "")
        raise Unusable("test", "test: no test passes" if tests.count(verdict.FAILED) else "test: no test ran", line)
    return kept


def write_names(path, stable, varying):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as sink:
        json.dump({"passedInBoth": {k: stable[k] for k in sorted(stable)}, "casesWithChangingNames": varying},
                  sink, indent=0, ensure_ascii=False)
        sink.write("\n")


# The move


class Mover:
    """The migration command, taken from its package, or any other command for a control."""

    def __init__(self, arguments):
        self.version = arguments.package_version
        if arguments.sabotage:
            self.version += "-sabotage"
        self.folder, self.commit = None, ""
        stamp = os.path.join(arguments.feed or "", arguments.package_version + ".commit")
        if os.path.exists(stamp):
            with open(stamp) as source_commit:
                self.commit = source_commit.read().strip()
        if arguments.mover:
            self.folder = os.path.abspath(arguments.mover_dir) if arguments.mover_dir else None
            self.command = arguments.mover.split()
            self.name = arguments.mover
            return
        with open(arguments.tool, "rb") as package:
            digest = hashlib.sha256(package.read()).hexdigest()[:12]
        self.folder = paths.scratch("mover-" + digest)
        with zipfile.ZipFile(arguments.tool) as package:
            settings = next(n for n in package.namelist() if n.endswith("DotnetToolSettings.xml"))
            entry = re.search(r'EntryPoint="([^"]+)"', package.read(settings).decode()).group(1)
            if not os.path.isdir(self.folder):
                package.extractall(self.folder)
                os.system("chmod -R a+rX '%s'" % self.folder)
        self.name = "%s sha256:%s" % (os.path.basename(arguments.tool), digest)
        self.command = ["dotnet", "/mover/%s/%s" % (os.path.dirname(settings), entry), "{path}", "--no-verify",
                        "--allow-dirty", "--source", mirror.BASE + "/v3/index.json", "--package-version", "{version}", "--report", "{report}"]

    def fill(self):
        values = {"{path}": "/work/repo", "{version}": self.version, "{report}": "/results/report.json"}
        return [values.get(part, part) for part in self.command]


def move_one(shared, record, before, names, mover, control):
    result = {"index": record["index"], "repo": record["repo"], "sha": record["sha"], "before": before["status"],
              "status": "failed", "reason": "", "error": "", "finished": ""}
    started = time.monotonic()
    with Attempt(shared, record, "sabotage" if mover.version.endswith("-sabotage") else "move") as project:
        try:
            move_steps(record, before, names, mover, control, project, result)
        except Unusable as failure:
            result["reason"], result["error"] = failure.reason, failure.error
        except Exception as error:
            traceback.print_exc()
            result["reason"], result["error"] = "harness: failed", "%s: %s" % (type(error).__name__, str(error)[:250])
        result["seconds"] = {**project.seconds, "total": round(time.monotonic() - started, 1)}
    result["finished"] = now()
    return result


def move_and_build(record, before, mover, project, result):
    """Fetches the project, moves it and builds its tests. Returns the built test projects, or raises why not."""
    fetch(project, record)
    tests = [t["project"] for t in before["testProjects"]]
    project.prepare(tests, before["sdk"])
    project.restore(tests)

    # The command edits the project's own pins and feeds, not the ones mounted over them.
    overrides, project.mounts.extra = project.mounts.extra, []
    if mover.folder:
        project.mounts.extra = [(mover.folder, "/mover")]
    # It looks up what packages depend on, and here the mirror is nuget.org.
    moved, output = project._step("move", mover.fill(), sandbox.Limits(seconds=600), network="mirror")
    result["exit"] = moved.exit
    try:
        report = json.loads(sandbox.read_untrusted(project.host["results"], "report.json", 20_000_000))
        result["changedFiles"] = len(report.get("changedFiles", []))
        findings = report.get("findings", [])
        result["findings"] = dict(Counter(f.get("kind") for f in findings))
        result["refused"] = [("%s: %s" % (f.get("where"), f.get("what")))[:300]
                             for f in findings if f.get("kind") == "Refused"][:20]
    except (OSError, ValueError, AttributeError):
        pass
    if moved.killed or moved.exit:
        what = "refused part of it" if moved.exit == 4 else "exit code %s" % moved.exit
        lines = result.get("refused") or [line for line in output.splitlines() if line.strip()][-1:] or [""]
        raise Unusable("move", "move: " + (moved.killed or what), lines[0][:300])

    project.mounts.extra = overrides
    project.prepare(tests, before["sdk"])
    ready = project.restore(tests)
    result["dropIn"] = sorted({t["dropIn"] for t in ready if t["dropIn"]})
    missing = [t for t in tests if t not in {r["project"] for r in ready}]
    if missing:
        with_error = open(os.path.join(project.host["logs"], sorted(os.listdir(project.host["logs"]))[-1]), errors="replace")
        with with_error:
            raise Unusable("restore", *verdict.classify("restore", with_error.read()))
    built, output, killed = project.build(ready, before["configuration"])
    if len(built) < len(tests):
        raise Unusable("build", *verdict.classify("build", output, killed))
    return built


def move_steps(record, before, names, mover, control, project, result):
    ready = move_and_build(record, before, mover, project, result)
    after, runs = project.test(ready, "after")
    result["counts"] = {k: after.count(k) for k in (verdict.PASSED, verdict.FAILED, verdict.SKIPPED)}
    failed, gone = verdict.compare_after(Counter(names["passedInBoth"]), names["casesWithChangingNames"], after)
    result["testsNowFailing"], result["testsGone"] = len(failed), len(gone)
    if failed or gone:
        result["firstTests"] = (failed + gone)[:20]
        killed = next((r["killed"] for r in runs.values() if r["killed"]), "")
        why = "stopped by the " + killed if killed else "tests that passed now fail" if failed else "tests disappeared"
        raise Unusable("test", "test: " + why, failure_line(project, (failed + gone)[0]))
    remaining = sorted({t["autoMapper"] for t in ready if t["autoMapper"]})
    if remaining and not control:
        result["autoMapperStillThere"] = remaining
        raise Unusable("move", "move: AutoMapper is still a dependency", ", ".join(remaining))
    if not control and mover.version not in result["dropIn"]:
        raise Unusable("move", "move: the tests do not use the drop-in", ", ".join(result["dropIn"]) or "it is not a dependency")
    result["status"] = "passed"


TESTS_NOW_FAIL = "test: tests that passed now fail"


def to_recheck(moves, rechecks, runs):
    """The newest moves that failed for nothing but failing tests, and were not yet repeated with that version."""
    done = {(r["repo"], r["sha"], r["packageVersion"], r["commit"]) for r in rechecks.load() if r["runs"] == runs}
    return [r for r in moves.latest().values() if r["reason"] == TESTS_NOW_FAIL and not r.get("testsGone")
            and (r["repo"], r["sha"], r["packageVersion"], r["commit"]) not in done]


def failed_in(project, built, names, runs, label):
    """Runs the tests again and again. Returns in how many runs each test failed, and how many runs finished."""
    failures, finished = Counter(), 0
    for number in range(1, runs + 1):
        tests, results = project.test(built, "%s%d" % (label, number))
        if any(why_unfinished(run) for run in results.values()):
            continue
        finished += 1
        failures.update(verdict.compare_after(Counter(names["passedInBoth"]), names["casesWithChangingNames"], tests)[0])
    return failures, finished


def recheck_one(shared, move, before, names, mover, runs):
    """Runs the same tests of the project as it was, and of the project as moved. The move's own verdict stays."""
    result = {"index": move["index"], "repo": move["repo"], "sha": move["sha"], "status": "not rechecked", "cause": "",
              "reason": "", "error": "", "tests": [], "runs": runs, "finished": "", "packageVersion": move["packageVersion"],
              "commit": move["commit"]}
    started = time.monotonic()
    wanted = [t["project"] for t in before["testProjects"]]
    try:
        with Attempt(shared, move, "recheck-before") as project:
            fetch(project, move)
            project.prepare(wanted, before["sdk"])
            built, output, killed = project.build(project.restore(wanted), before["configuration"])
            if len(built) < len(wanted):
                raise Unusable("build", *verdict.classify("build", output, killed))
            failed_before, result["runsFinishedBefore"] = failed_in(project, built, names, runs, "before")
        with Attempt(shared, move, "recheck-after") as project:
            built = move_and_build(move, before, mover, project, {})
            failed_after, result["runsFinishedAfter"] = failed_in(project, built, names, runs, "after")
        watched = set(move["firstTests"])
        if move["testsNowFailing"] > len(watched):
            # The move's record names only the first of them, so what fails in the repeats is added.
            watched |= set(failed_after)
        cause, result["tests"] = verdict.recheck(sorted(watched), failed_before, failed_after)
        if cause == verdict.ONLY_AFTER_IT and result["runsFinishedBefore"] < runs:
            raise Unusable("test", "recheck: only %d of %d runs without the move finished" % (result["runsFinishedBefore"], runs))
        if cause == verdict.IN_NEITHER and min(result["runsFinishedBefore"], result["runsFinishedAfter"]) < runs:
            raise Unusable("test", "recheck: not every run finished, so nothing can be said about the cause")
        result["status"], result["cause"] = "rechecked", cause
    except Unusable as failure:
        result["reason"], result["error"] = failure.reason, failure.error
    except Exception as error:
        traceback.print_exc()
        result["reason"], result["error"] = "harness: failed", "%s: %s" % (type(error).__name__, str(error)[:250])
    result["seconds"] = {"total": round(time.monotonic() - started, 1)}
    result["finished"] = now()
    return result


def failure_line(project, name):
    return name[:300]


def load_list(path):
    with open(path) as candidates:
        records = json.load(candidates)
    for index, record in enumerate(records):
        record["index"] = index
        if not source.valid(record):
            raise SystemExit("not a repository and commit: %r" % record)
    return records


def slice_of(records, arguments):
    """The part of the list this machine takes. Positions stay those of the whole list."""
    end = arguments.start + arguments.count if arguments.count else None
    return records[arguments.start:end]


def drive(shared, records, workers, work, finished):
    """Runs work over records in order, trimming the shared packages between projects when they grow."""
    pending, lock, stop = list(records), threading.Lock(), threading.Event()
    trimming = threading.Lock()

    def loop():
        while not stop.is_set():
            with trimming:
                pass
            with lock:
                if not pending:
                    return
                record = pending.pop(0)
            shared.enter()
            try:
                result = work(record)
            finally:
                shared.leave()
            if finished(result):
                stop.set()
            if shared.pause_to_trim() and trimming.acquire(blocking=False):
                try:
                    with shared.gate:
                        shared.gate.wait_for(lambda: shared.running == 0)
                finally:
                    trimming.release()

    with ThreadPoolExecutor(workers) as pool:
        for future in [pool.submit(loop) for _ in range(workers)]:
            future.result()


def say(result):
    why = " (%s) %s" % (result["reason"], result["error"][:140]) if result["reason"] else ""
    counts = result.get("counts") or {}
    print("%s #%d %s: %s%s [%s passed, %s failed, %ss]" % (
        result["finished"][11:19], result["index"], result["repo"], result["status"], why,
        counts.get("passed", 0), counts.get("failed", 0), result["seconds"]["total"]), flush=True)


def forget_failures(results, pattern):
    if pattern:
        results.drop(lambda r: r["reason"] and re.search(pattern, "%s %s" % (r["reason"], r["error"])))


def baseline(arguments):
    results = Results(arguments.results, "baseline")
    forget_failures(results, arguments.retry)
    known = results.load()
    done = {(r["repo"], r["sha"]) for r in known}
    greens = sum(r["status"] == GREEN for r in known)
    records = [r for r in slice_of(load_list(arguments.list), arguments) if (r["repo"], r["sha"]) not in done]
    if arguments.limit:
        records = records[:arguments.limit]
    shared = Shared()

    def finished(result):
        nonlocal greens
        results.add(result)
        say(result)
        greens += result["status"] == GREEN
        return bool(arguments.stop_at_green and greens >= arguments.stop_at_green)

    try:
        drive(shared, records, arguments.workers, lambda r: baseline_one(shared, r, results), finished)
    finally:
        shared.close()


def already_moved(results, version, resample, wanted, sabotage=False):
    """With a new version, what failed is tried again, and so are the wanted passes that were checked longest ago."""
    latest = results.latest()
    old_passes = sorted((k for k, r in latest.items() if k in wanted and r["status"] == "passed" and r["packageVersion"] != version),
                        key=lambda k: latest[k]["finished"])
    # Tests that notice a sabotaged drop-in are that run's answer, not a failure to try again.
    again = {k for k, r in latest.items() if r["status"] != "passed" and r["packageVersion"] != version
             and not (sabotage and "testsNowFailing" in r)}
    return set(latest) - again - set(old_passes[:resample])


def move(arguments):
    mover = Mover(arguments)
    kind = "sabotage" if arguments.sabotage else "control" if arguments.control else "move"
    results = Results(arguments.results, kind if not arguments.label else "%s-%s" % (kind, arguments.label))
    forget_failures(results, arguments.retry)
    before = {(r["repo"], r["sha"]): r for r in Results(arguments.results, "baseline").load()}
    wanted = (GREEN,) if arguments.green_only else (GREEN, PARTLY)
    records = [r for r in slice_of(load_list(arguments.list), arguments)
               if before.get((r["repo"], r["sha"]), {}).get("status") in wanted]
    done = already_moved(results, mover.version, arguments.resample, {(r["repo"], r["sha"]) for r in records}, arguments.sabotage)
    records = [r for r in records if (r["repo"], r["sha"]) not in done]
    if arguments.limit:
        records = records[:arguments.limit]
    shared = Shared(arguments.feed)
    if arguments.sabotage and not any(mover.version.lower() in v for v in shared.store.local().values()):
        raise SystemExit("the feed holds no package with version %s, see README.md" % mover.version)

    def one(record):
        with open(results.names_file(record)) as names:
            result = move_one(shared, record, before[record["repo"], record["sha"]], json.load(names), mover, arguments.control)
        result["mover"], result["packageVersion"], result["commit"] = mover.name, mover.version, mover.commit
        return result

    def finished(result):
        results.add(result)
        say(result)

    try:
        drive(shared, records, arguments.workers, one, finished)
    finally:
        shared.close()


def recheck(arguments):
    """Says why moves failed. It changes no status and no total."""
    mover = Mover(arguments)
    moves, results = Results(arguments.results, "move"), Results(arguments.results, "recheck")
    before = Results(arguments.results, "baseline").latest()
    listed = {(r["repo"], r["sha"]) for r in slice_of(load_list(arguments.list), arguments)}
    records = []
    for record in to_recheck(moves, results, arguments.runs):
        if (record["repo"], record["sha"]) not in listed:
            continue
        if (record["packageVersion"], record["commit"]) != (mover.version, mover.commit):
            print("#%d %s failed with %s (%s), move it with this version first" % (
                record["index"], record["repo"], record["packageVersion"], record["commit"]))
            continue
        records.append(record)
    if arguments.limit:
        records = records[:arguments.limit]
    shared = Shared(arguments.feed)

    def one(record):
        with open(moves.names_file(record)) as names:
            result = recheck_one(shared, record, before[record["repo"], record["sha"]], json.load(names), mover, arguments.runs)
        result["mover"] = mover.name
        return result

    def finished(result):
        results.add(result)
        print("%s #%d %s: %s [%ss]" % (result["finished"][11:19], result["index"], result["repo"],
                                       result["cause"] or "%s (%s) %s" % (result["status"], result["reason"], result["error"][:140]),
                                       result["seconds"]["total"]), flush=True)
        for row in result["tests"]:
            print("  failed in %d runs before and %d after, of %d each: %s" % (
                row["failedBefore"], row["failedAfter"], result["runs"], row["test"]), flush=True)

    try:
        drive(shared, records, arguments.workers, one, finished)
    finally:
        shared.close()


def merge(arguments):
    """Joins result folders from several machines into one, in list order. Nothing is dropped quietly."""
    conflicts = 0
    names = sorted({n for folder in arguments.folders for n in os.listdir(folder) if n.endswith(".jsonl")})
    for name in names:
        target = Results(arguments.results, name[:-len(".jsonl")])

        def key(r):
            return r["repo"], r["sha"], r.get("packageVersion"), r.get("commit")

        joined = {key(r): (r, arguments.results) for r in target.load()}
        for folder in arguments.folders:
            for record in Results(folder, target.name).load():
                known = joined.setdefault(key(record), (record, folder))[0]
                if known["status"] != record["status"]:
                    conflicts += 1
                    print("%s: %s is %s here and %s in %s, kept the first" % (
                        name, record["repo"], known["status"], record["status"], folder))
        rows = sorted(joined.values(), key=lambda pair: (pair[0]["index"], pair[0]["finished"]))
        if target.name == "baseline":
            for record, folder in rows:
                source_file = Results(folder, "baseline").names_file(record)
                if record["status"] != NOT_USABLE and folder != arguments.results:
                    os.makedirs(os.path.join(arguments.results, "tests"), exist_ok=True)
                    shutil.copyfile(source_file, target.names_file(record))
        with open(target.path + ".part", "w") as sink:
            sink.writelines(json.dumps(record) + "\n" for record, _ in rows)
        os.rename(target.path + ".part", target.path)
        print("%s: %d records" % (name, len(rows)))
    if conflicts:
        raise SystemExit("%d projects had different answers on different machines, listed above" % conflicts)


def counted_moves(folder):
    """The newest move of each project, except that luck does not count.

    When a recheck showed the failing tests also fail without the move, a later pass says nothing about the
    newer version: those tests pass at random. The failure stays the project's answer.
    """
    random = {(r["repo"], r["sha"]) for r in Results(folder, "recheck").load() if r["cause"] == verdict.WITHOUT_IT_TOO}
    answers = {}
    for row in Results(folder, "move").load():
        key = row["repo"], row["sha"]
        lucky = (key in random and row["status"] == "passed" and key in answers
                 and answers[key]["reason"] == TESTS_NOW_FAIL)
        if not lucky:
            answers[key] = row
    return answers


def headline(folder, stop_at_green):
    """How many passed, and of those, how many have tests that would have noticed a broken map.

    A project whose tests never call a map passes whatever the drop-in does, so the two belong together.
    The list ends for the headline at the last green project the rule counts. Everything after it is extra.
    """
    before = sorted(Results(folder, "baseline").latest().values(), key=lambda r: r["index"])
    greens = [r["index"] for r in before if r["status"] == GREEN]
    stop = greens[stop_at_green - 1] if stop_at_green and len(greens) >= stop_at_green else None
    counted = [r for r in before if stop is None or r["index"] <= stop]
    last = counted[-1]["index"] if counted else -1
    counts = {"stopsAtGreen": stop_at_green, "stopsAtPosition": stop, "positionsNotTriedBefore": last + 1 - len(counted)}
    moves, broken = counted_moves(folder), Results(folder, "sabotage").latest()
    for prefix, rows in (("", counted), ("extra ", before[len(counted):])):
        for status in (GREEN, PARTLY):
            group = [(r["repo"], r["sha"]) for r in rows if r["status"] == status]
            moved = [k for k in group if k in moves]
            passed = [k for k in moved if moves[k]["status"] == "passed"]
            ran = [broken[k] for k in passed if k in broken and "testsNowFailing" in broken[k]]
            noticed = sum(bool(r["testsNowFailing"] or r["testsGone"]) for r in ran)
            counts[prefix + status] = {
                "projects": len(group), "moved": len(moved), "passed": len(passed),
                "passedAndNoticeWhenEveryMapThrows": noticed, "passedAndDoNotNotice": len(ran) - noticed,
                "passedAndNotCheckedYet": len(passed) - len(ran)}
    return counts


def failures(rows, rechecks):
    """The failed moves. A recheck of that same move stands next to it, and it stays a failure.

    A recheck of another version is named with that version, and only where it showed that the tests fail at
    random, because that is what keeps a later lucky pass from counting.
    """
    known = {(r["repo"], r["sha"], r["packageVersion"], r["commit"]): r for r in rechecks}
    at_random = {(r["repo"], r["sha"]): r for r in rechecks if r["cause"] == verdict.WITHOUT_IT_TOO}
    listed = []
    for row in rows:
        if row["status"] == "passed":
            continue
        entry = {k: row[k] for k in ("repo", "before", "reason", "error")}
        project = row["repo"], row["sha"]
        again = known.get((*project, row["packageVersion"], row["commit"]))
        if again:
            entry["recheck"] = again["cause"] or again["reason"]
        elif row["reason"] == TESTS_NOW_FAIL and project in at_random:
            again = at_random[project]
            entry["recheckWithAnotherVersion"] = again["packageVersion"] + ": " + again["cause"]
        if again:
            entry["recheckedTests"] = ["%s failed in %d of %d runs before the move and %d of %d after" % (
                t["test"], t["failedBefore"], again["runsFinishedBefore"], t["failedAfter"], again["runsFinishedAfter"])
                for t in again["tests"]]
        listed.append(entry)
    return listed


def summary(arguments):
    before = Results(arguments.results, "baseline").load()
    tried = {r["index"] for r in before}
    text = {"candidatesTried": len(before),
            "triedFromTheTopWithoutAGap": next(i for i in range(len(tried) + 1) if i not in tried)}
    text["baseline"] = dict(Counter(r["status"] for r in before))
    if not arguments.totals_only:
        text["notUsableReasons"] = dict(Counter(r["reason"] for r in before if r["status"] == NOT_USABLE).most_common())
    text["testsPassingBefore"] = {s: sum(r.get("passedInBoth", 0) for r in before if r["status"] == s) for s in (GREEN, PARTLY)}
    text["headline"] = headline(arguments.results, arguments.stop_at_green)
    for name in sorted(os.listdir(arguments.results)):
        match = re.fullmatch(r"((move|control|sabotage)(-.*)?)\.jsonl", name)
        if not match:
            continue
        history = Results(arguments.results, match.group(1))
        newest = counted_moves(arguments.results) if match.group(1) == "move" else history.latest()
        rows = list(newest.values())
        section = {}
        for status in (GREEN, PARTLY):
            group = [r for r in rows if r["before"] == status]
            section[status] = {"moved": len(group), **Counter(r["status"] for r in group)}
            section[status]["notTriedYet"] = sum(r["status"] == status for r in before) - len(group)
            if match.group(2) == "sabotage":
                section[status]["testsNoticed"] = sum(bool(r.get("testsNowFailing") or r.get("testsGone")) for r in group)
        section["mover"] = sorted({"%s, package %s" % (r["mover"], r["packageVersion"]) for r in rows})
        passed_once = {(r["repo"], r["sha"]) for r in history.load() if r["status"] == "passed"}
        worse = [r["repo"] for r in rows if r["status"] != "passed" and (r["repo"], r["sha"]) in passed_once]
        section["passedWithAnOlderVersionAndFailNow"] = len(worse) if arguments.totals_only else worse
        if not arguments.totals_only:
            section["failureReasons"] = dict(Counter(r["reason"] for r in rows if r["status"] != "passed").most_common())
            section["failures"] = failures(
                rows, Results(arguments.results, "recheck").load() if match.group(1) == "move" else [])
        text[match.group(1)] = section
    if arguments.totals_only:
        print(json.dumps(text, indent=2))
        return
    path = os.path.join(arguments.results, "summary.json")
    with open(path, "w") as sink:
        json.dump(text, sink, indent=2)
        sink.write("\n")
    print(json.dumps({k: v for k, v in text.items()}, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(required=True)

    def add(name, action):
        command = commands.add_parser(name)
        command.set_defaults(action=action)
        command.add_argument("--results", default=os.path.join(HERE, "results", "open"))
        return command

    for name, action in (("baseline", baseline), ("move", move), ("recheck", recheck)):
        command = add(name, action)
        command.add_argument("--list", default=os.path.join(HERE, "open", "candidates.json"))
        command.add_argument("--workers", type=int, default=2)
        command.add_argument("--limit", type=int, default=0, help="stop after this many projects")
        command.add_argument("--start", type=int, default=0, help="first position in the list, from 0")
        command.add_argument("--count", type=int, default=0, help="how many positions from there, 0 for the rest")
        if name != "recheck":
            command.add_argument("--retry", help="forget projects that failed for a reason matching this, and try them again")
        if name == "baseline":
            command.add_argument("--stop-at-green", type=int, default=0)
            continue
        command.add_argument("--tool", help="the migration command's package, a .nupkg file")
        command.add_argument("--feed", help="folder with our own unpublished packages")
        command.add_argument("--package-version", default="0.0.0")
        command.add_argument("--mover", help="another command to run instead, with {path} {version} {report}")
        command.add_argument("--mover-dir", help="folder that command needs, mounted at /mover")
        if name == "recheck":
            command.add_argument("--runs", type=int, default=10, help="how often to run the tests of each version")
            command.set_defaults(sabotage=False)
            continue
        command.add_argument("--control", action="store_true", help="the mover changes nothing, so AutoMapper may stay")
        command.add_argument("--sabotage", action="store_true", help="use the <version>-sabotage packages, whose maps throw")
        command.add_argument("--resample", type=int, default=0,
                             help="also repeat this many projects that passed with an older version")
        command.add_argument("--green-only", action="store_true")
        command.add_argument("--label", default="", help="keeps this run's results apart")
    add("merge", merge).add_argument("folders", nargs="+", help="result folders from other machines")
    command = add("summary", summary)
    command.add_argument("--totals-only", action="store_true")
    command.add_argument("--stop-at-green", type=int, default=350,
                         help="green projects the headline counts, in list order, 0 for all")

    arguments = parser.parse_args()
    if arguments.action in (move, recheck) and not (arguments.tool or arguments.mover):
        parser.error("this needs --tool or --mover")
    arguments.action(arguments)


if __name__ == "__main__":
    main()
