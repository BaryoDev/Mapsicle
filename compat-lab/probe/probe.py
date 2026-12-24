#!/usr/bin/env python3
"""Compares what a project's own mapping configuration gives before and after the move. See README.md."""
import argparse
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import traceback
import zipfile
from collections import Counter
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
LAB = os.path.dirname(HERE)
sys.path[:0] = [LAB, HERE]

import compare  # noqa: E402
import run as lab  # noqa: E402
from kept import Kept  # noqa: E402
from lablib import paths, sandbox, source, verdict  # noqa: E402
from lablib.project import PROJECT_FILE, Project, Unusable  # noqa: E402

OUT = "/work/repo/out"
OWN, FOURTEEN, MOVED = "own", "14", "moved"
FOURTEEN_MOVER = ["/usr/bin/python3.12", "-I", "/mover/mover.py", "{path}", "{report}"]
RESTARTS = 500
HANGS = 2  # how often one map may take up all of its time before the rest of its cases is left out
MORE_CONTROLS = 3
RUN_SECONDS = 900
KEPT_LIMIT = 9 * sandbox.GB
RUNNER = "MappingProbe"


def build_runner():
    target = paths.scratch("probe-runner")
    with tempfile.TemporaryDirectory() as folder:
        shutil.copytree(os.path.join(HERE, "runner"), os.path.join(folder, "runner"), ignore=shutil.ignore_patterns("bin", "obj"))
        done = subprocess.run(["dotnet", "build", os.path.join(folder, "runner"), "-c", "Release", "-o", target, "-v:q", "-nologo", "-m:2"],
                              capture_output=True, text=True, cwd=folder)
    if done.returncode:
        raise SystemExit(done.stdout + done.stderr)
    with open(os.path.join(target, RUNNER + ".dll"), "rb") as built:
        return built.read()


# Building and keeping


def outputs(project, built, kept):
    """The output folder of each test project that uses the mapper. A project can have old copies of it in git, below it."""
    found = []
    for item in built:
        folder = os.path.join(project.repo, os.path.dirname(item["project"]))
        stem = os.path.splitext(os.path.basename(item["project"]))[0]
        places = []
        for at, folders, names in os.walk(folder):
            folders[:] = [f for f in folders if f not in ("obj", "node_modules", ".git", "ref", "publish")]
            if not {"AutoMapper.dll", "Mapsicle.Compat.dll"} & set(names):
                continue
            pairs = [n[:-len(".deps.json")] for n in names if n.endswith(".deps.json") and n[:-len(".deps.json")] + ".runtimeconfig.json" in names]
            for name in pairs:
                places.append((name == stem, item["framework"].lower() in at.lower(), project.configuration.lower() in at.lower(), -at.count(os.sep), len(pairs) == 1, at, name))
        if not places:
            continue
        best = max(places)
        found.append({"project": item["project"], "name": best[6], "framework": item["framework"], "files": kept.add_folder(best[5])})
    return found


def build_lane(shared, record, before, kept, name, mover=None):
    """Builds the project once more, as it is or after a command has changed it, and keeps what came out."""
    lane = {"outputs": [], "problem": ""}
    tests = before.get("projects") or test_projects(before)
    started = time.monotonic()
    with lab.Attempt(shared, record, "probe-" + name) as project:
        try:
            lab.fetch(project, record)
            if name == OWN:
                lane["profilesInSource"] = sum(profiles_in_source(project).values())
                if before.get("apps"):
                    tests, lane["seen"] = applications(project, tests)
                    if not tests:
                        raise Unusable("build", "no application holds a map that the test projects miss")
                lane["projects"] = tests
            project.prepare(tests, before["sdk"])
            ready = project.restore(tests)
            if mover:
                overrides, project.mounts.extra = project.mounts.extra, [(mover.folder, "/mover")]
                moved, output = project._step("move", mover.fill(), sandbox.Limits(seconds=600), network="mirror")
                if moved.killed or moved.exit:
                    lines = refusals(project) or [line for line in output.splitlines() if line.strip()][-1:] or [""]
                    raise Unusable("move", "move: exit code %s %s" % (moved.exit, moved.killed), lines[0][:300])
                project.mounts.extra = overrides
                project.prepare(tests, before["sdk"])
                ready = project.restore(tests)
            shared.used(project.libraries)
            lane["mapper"] = sorted({t.get("dropIn") or t["autoMapper"] or "" for t in ready})
            built, output, killed = project.build(ready, before["configuration"])
            if len(built) < len(tests):
                lane["problem"] = "%d of %d test projects: %s" % (len(tests) - len(built), len(tests), ": ".join(verdict.classify("build", output, killed)))
            lane["outputs"] = outputs(project, built, kept)
        except Unusable as failure:
            lane["problem"] = "%s: %s" % (failure.reason, failure.error)
    lane["seconds"] = round(time.monotonic() - started, 1)
    return lane


def refusals(project):
    try:
        report = json.loads(sandbox.read_untrusted(project.host["results"], "report.json", 20_000_000))
        return [("%s: %s" % (f.get("where"), f.get("what")))[:300] for f in report.get("findings", []) if f.get("kind") == "Refused"][:20]
    except (OSError, ValueError, AttributeError):
        return []


def test_projects(before):
    """A test project on version 15 or later is outside what the drop-in stands in for."""
    return [t["project"] for t in before["testProjects"] if t["autoMapper"] and int(t["autoMapper"].split(".")[0]) < 15]


PROFILE_CLASS = re.compile(r"\bclass\s+\w+[^{;]*?:\s*(?:AutoMapper\.)?Profile\b")
ANY_MAP = re.compile(PROFILE_CLASS.pattern + r"|\bCreateMap\s*[<(]")


def profiles_in_source(project, pattern=PROFILE_CLASS):
    """How many classes derive from Profile in the text, by the project file they belong to."""
    count, owners = Counter(), {}
    for path in project.find(PROJECT_FILE.match):
        owners.setdefault(os.path.dirname(path), path)
    for path in project.find(lambda n: n.endswith(".cs")):
        try:
            found = len(pattern.findall(project.read(path)))
        except (OSError, ValueError):
            continue
        folder = os.path.dirname(path)
        while folder and folder not in owners:
            folder = os.path.dirname(folder)
        if found:
            count[owners.get(folder, "")] += found
    return count


def applications(project, tests):
    """Applications that hold maps no test project builds, and the names of what the test projects do build."""
    covered = project.closure(tests)
    missing = {path for path in profiles_in_source(project, ANY_MAP) if path and path not in covered}
    chosen = []
    programs = {}
    for path in project.find(PROJECT_FILE.match):
        text = project.read(path)
        if re.search(r'Sdk="Microsoft\.NET\.Sdk\.(Web|Worker|Razor)"|<OutputType>\s*Exe', text, re.I) and "Microsoft.NET.Test.Sdk" not in text:
            programs[path] = set(project.closure([path])) & missing
    while missing and programs:
        best = max(sorted(programs), key=lambda p: len(programs[p] & missing))
        if not programs[best] & missing:
            break
        chosen.append(best)
        missing -= programs[best]
    return chosen, sorted(os.path.splitext(os.path.basename(p))[0] for p in covered)


def swap_in_fourteen(own, kept, store):
    """The project's own build with version 14's file in place of its own, for when 14 does not restore or compile.

    Version 14 needs .NET 8, so an older project is run on 8 here.
    """
    with zipfile.ZipFile(store.package("automapper", "14.0.0")) as package:
        library = kept.add_bytes(package.read("lib/net8.0/AutoMapper.dll"))
    lane = {"outputs": [], "problem": "", "swapped": True}
    for output in own["outputs"]:
        files = {**output["files"], "AutoMapper.dll": library}
        settings = output["name"] + ".runtimeconfig.json"
        text = json.loads(kept.read(files[settings]))
        options = text["runtimeOptions"]
        for framework in options.get("frameworks", [options.get("framework", {})]):
            if int(framework.get("version", "8").split(".")[0]) < 8:
                framework["version"] = "8.0.0"
        files[settings] = kept.add_bytes(json.dumps(text).encode())
        lane["outputs"].append({**output, "files": files})
    return lane


def in_drop_in(output, kept):
    """Where each library of the drop-in lies in its package, as the build says it. None for one it does not use."""
    text = kept.read(output["files"][output["name"] + ".deps.json"]).decode()
    return {name: re.search(r'"(lib/[^"/]+/%s\.dll)"' % re.escape(name), text) for name in ("Mapsicle", "Mapsicle.Compat")}


def only_on_the_drop_in(lane, kept):
    """Without the test projects that still run on what another package brings, which would be compared with themselves."""
    without = [o["project"] for o in lane["outputs"] if None in in_drop_in(o, kept).values()]
    if not without:
        return lane
    problem = "; ".join([lane["problem"]] * bool(lane["problem"]) + ["not on the drop-in: " + ", ".join(without)])
    return {**lane, "outputs": [o for o in lane["outputs"] if o["project"] not in without], "problem": problem}


def swap_drop_in(lane, kept, feed, version):
    """The moved build with another build of the drop-in. The project itself is not compiled again."""
    packages = {}
    for name in ("Mapsicle", "Mapsicle.Compat"):
        with open(os.path.join(feed, "%s.%s.nupkg" % (name, version)), "rb") as source_file:
            packages[name] = zipfile.ZipFile(io.BytesIO(source_file.read()))
    lane = only_on_the_drop_in(lane, kept)
    swapped = [{**output, "files": {**output["files"], **{name + ".dll": kept.add_bytes(packages[name].read(path.group(1)))
                                                          for name, path in in_drop_in(output, kept).items()}}}
               for output in lane["outputs"]]
    return {**lane, "outputs": swapped, "mapper": [version]}


# Running


class Runner:
    def __init__(self, shared, kept, code):
        self.shared, self.kept, self.code, self.variables = shared, kept, code, {}

    def open(self, files):
        folder = tempfile.mkdtemp(prefix="p%d-" % os.getpid(), dir=paths.scratch("work"))
        project = Project(folder, self.shared)
        os.makedirs(project.repo)
        self.kept.lay_out(files, os.path.join(project.repo, "out"), sandbox.UID)
        with open(os.path.join(project.repo, "out", RUNNER + ".dll"), "wb") as sink:
            sink.write(self.code)
        return project

    def _start(self, project, output, arguments, seconds, variables=None):
        base = "%s/%s" % (OUT, output["name"])
        project.steps += 1
        log = os.path.join(project.host["logs"], "%03d.log" % project.steps)
        result = sandbox.run(
            ["dotnet", "exec", "--depsfile", base + ".deps.json", "--runtimeconfig", base + ".runtimeconfig.json",
             "--additionalprobingpath", "/shared", "%s/%s.dll" % (OUT, RUNNER), *arguments],
            project.mounts, log, limits=sandbox.Limits(seconds=seconds), cwd=OUT,
            variables={"PROBE_DEPS": output["name"] + ".deps.json", **self.variables, **(variables or {})})
        with open(log, errors="replace") as text:
            return result, text.read(200_000)

    def look(self, output, seen):
        project = self.open(output["files"])
        try:
            result, text = self._start(project, output, ["look", "/results/plan.json", *([",".join(seen)] if seen else [])], 300)
            try:
                return json.loads(sandbox.read_untrusted(project.host["results"], "plan.json", 50_000_000)), ""
            except (OSError, ValueError):
                return None, problem(result, text)
        finally:
            shutil.rmtree(project.root, ignore_errors=True)

    def run(self, output, plan, variables=None):
        """Runs every case. A case that ends the process is noted, and the run goes on after it.

        A case that hangs costs the time limit, so a map that hangs twice is given up and the run goes on with the next.
        """
        project = self.open(output["files"])
        data, ended, hangs, fatal, why = b"", {}, Counter(), None, ""
        deadline = time.monotonic() + RUN_SECONDS
        try:
            with open(os.path.join(project.host["lab"], "plan.json"), "w") as sink:
                json.dump(plan, sink)
            for attempt in range(RESTARTS):
                name = "run%d.jsonl" % attempt
                left = int(deadline - time.monotonic())
                if left < 5:
                    why = "out of time"
                    break
                given_up = sorted(m for m, count in hangs.items() if count >= HANGS)
                result, text = self._start(project, output, ["run", "/lab/plan.json", "/results/" + name, *([fatal] if fatal else []),
                                                         *([",".join(given_up)] if given_up else [])], left, variables)
                try:
                    part = sandbox.read_untrusted(project.host["results"], name, 900_000_000)
                except (OSError, ValueError):
                    part = b""
                data += part
                if "Unhandled exception." in text and "at MappingProbe.Dump." in text:
                    raise RuntimeError("the probe itself failed at %s: %s" % (last_line(part)[0], problem(result, text)))
                last, hang, done = last_line(part)
                if done:
                    break
                if last is None or last == fatal or result.killed:
                    why = result.killed or problem(result, text)
                    break
                fatal = last
                ended[last] = compare.HANGS if hang else "ends the process"
                hangs["/".join(last.split("/")[:2])] += hang
            else:
                why = "stopped after %d restarts" % RESTARTS
            return compare.Run(data, ended), why
        finally:
            shutil.rmtree(project.root, ignore_errors=True)


def last_line(part):
    """The case that was running when the output stops."""
    last, hang = None, False
    for line in reversed(part[-20_000_000:].split(b"\n")):
        try:
            record = json.loads(line)
        except ValueError:
            continue
        if record.get("done"):
            return None, False, True
        if "hang" in record:
            hang = True
        elif "s" in record:
            return record["s"], hang, False
        elif "id" in record and last is None:
            last = record["id"]
    return last, hang, False


def problem(result, text):
    lines = [line.strip() for line in text.splitlines() if line.strip()]
    at = next((n for n, line in enumerate(lines) if re.search(r"Unhandled exception|error|overflow", line, re.I)), 0)
    # dotnet writes only "Error:" on the first line when a package is gone, and which one on the next.
    best = " ".join(lines[at:at + 4]) if lines and lines[at].endswith(":") else "".join(lines[at:at + 1])
    return ("%s exit code %s: %s" % (result.killed, result.exit, best)).strip()[:300]


def say_what_is_lost(result, before):
    """A kept build that cannot start any more takes its maps out of the totals, which has to be seen."""
    found, earlier = result["maps"].get("found", 0), None
    if before and "found" in before["maps"]:
        earlier = max(before["maps"]["found"], before.get("foundBefore", 0))
    if earlier is None:
        if any(": not looked at: " in p for p in result["problems"]):
            result["problems"].insert(0, "a kept build cannot start, so maps may be missing, set it aside and use run")
    elif found < earlier:
        result["foundBefore"] = earlier
        result["problems"].insert(0, "%d of the %d maps found before are missing, set the kept build aside and use run" % (earlier - found, earlier))


def probe(runner, record, stored):
    """All lanes of one project, from what was kept. Returns the project's line and one line per map."""
    lanes = stored["lanes"]
    result = {"index": record["index"], "repo": record["repo"], "sha": record["sha"], "before": stored["before"],
              "own": lanes[OWN].get("mapper"), "dropIn": lanes[MOVED].get("mapper"), "movedAsText": lanes[MOVED].get("movedAsText", ""), "fourteen": "", "problems": [],
              "profilesInSource": lanes[OWN].get("profilesInSource"), "profiles": Counter(), "configurations": [], "maps": Counter(),
              "cases": Counter(), "casesWhereTheControlThrew": 0, "alwaysThrew": 0}
    maps, seen, reached = [], set(lanes[OWN].get("seen", [])), []
    for name, lane in lanes.items():
        if lane["problem"]:
            result["problems"].append("%s: %s" % (name, lane["problem"]))
    fourteen = lanes.get(FOURTEEN)
    result["fourteen"] = "the project uses it" if lanes[OWN].get("mapper") == ["14.0.0"] else "not needed" if fourteen is None else \
        "swapped in" if fourteen.get("swapped") else "built with it, on .NET 8" if fourteen.get("raised") else "built with it"
    for output in lanes[OWN]["outputs"]:
        def in_lane(lane):
            return next((o for o in lane["outputs"] if o["project"] == output["project"]), None) if lane else None

        plan, why = runner.look(output, sorted(seen))
        if plan is None:
            result["problems"].append("%s: not looked at: %s" % (output["project"], why))
            continue
        seen.update(plan["assemblies"])
        result["typesNotLoaded"] = result.get("typesNotLoaded", 0) + plan["typesNotLoaded"]
        result["attributesNotScanned"] = result.get("attributesNotScanned", 0) + plan["attributesNotScanned"]
        for profile in plan["profiles"]:
            result["profiles"][profile["made"]] += 1
            if profile["made"] == "not made":
                result.setdefault("profilesNotMade", []).append("%s: %s" % (profile["type"].split(",")[0], profile["why"]))
        if not any(c["maps"] or c["skipped"].startswith("it cannot") for c in plan["configurations"]):
            continue
        moved = in_lane(lanes[MOVED])
        if moved is None:
            result["problems"].append("%s: no moved build to compare with" % output["project"])
            result["maps"][compare.NOT_COMPARED] += compare.maps_in(plan)
            continue
        runs = {}
        for name, build in ((OWN, output), ("again", output), (FOURTEEN, in_lane(fourteen)), (MOVED, moved)):
            if build is None:
                runs[name] = None
                continue
            runs[name], why = runner.run(build, plan)
            if why:
                result["problems"].append("%s, %s: %s" % (output["project"], name, why))
        if fourteen is None and result["fourteen"] == "the project uses it":
            runs[FOURTEEN] = runs[OWN]
        reached.append(runs[MOVED].library)
        configurations, found = compare.project(plan, runs[OWN], runs["again"], runs[FOURTEEN], runs[MOVED])
        if any(m["verdict"] in (compare.OURS, compare.UNEXPLAINED) for m in [*configurations, *found]):
            # A value that seldom changes, such as the order of a hash table, can look the same in two runs.
            runs["again"].more = [runner.run(output, plan)[0] for _ in range(MORE_CONTROLS)]
            if fourteen is not None and runs[FOURTEEN]:
                runs[FOURTEEN].more = [runner.run(in_lane(fourteen), plan)[0] for _ in range(MORE_CONTROLS)]
            configurations, found = compare.project(plan, runs[OWN], runs["again"], runs[FOURTEEN], runs[MOVED])
        result["configurations"] += configurations
        maps += found
        trouble = result.setdefault("trouble", {})
        for what, count in runs[OWN].trouble.items():
            trouble[what] = max(count, trouble.get(what, 0))
    result["dropInLoaded"] = sorted({r for r in reached if r})
    for item in maps:
        result["maps"][item["verdict"]] += 1
        for name, count in item.get("cases", {}).items():
            result["cases"][name] += count
        result.setdefault("whyCasesWereNotCompared", Counter()).update(item.get("reasons", {}))
        result["casesWhereTheControlThrew"] += item.get("controlThrew", 0)
        result["alwaysThrew"] += item.get("alwaysThrew", False)
    result["distinctMaps"] = len({m["map"] for m in maps})
    result["reasons"] = Counter(m.get("reason") for m in maps if m["verdict"] == compare.NOT_COMPARED)
    result["maps"]["found"] = sum(v for k, v in result["maps"].items())
    return result, [{"repo": record["repo"], **m} for m in maps]


# Commands


def folder_of(name):
    return os.path.abspath(name) if os.sep in name else os.path.join(HERE, "results", name)


class Output:
    def __init__(self, name):
        self.projects = lab.Results(folder_of(name), "projects")
        self.maps = lab.Results(folder_of(name), "maps")
        self.lock = threading.Lock()

    def before(self, repo):
        with self.lock:
            return next((r for r in self.projects.load() if r["repo"] == repo), None)

    def replace(self, result, maps):
        with self.lock:
            self._replace(result, maps)

    def _replace(self, result, maps):
        self.projects.drop(lambda r: r["repo"] == result["repo"])
        self.maps.drop(lambda r: r["repo"] == result["repo"])
        self.projects.add(result)
        for item in maps:
            if item["verdict"] != compare.IDENTICAL or item.get("reasons") or item.get("alwaysThrew") or item.get("doesNotComeBack"):
                self.maps.add(item)


def merge(target, folders):
    """Joins result folders from several machines, in list order. A project probed twice must have the same answer in both."""
    projects, maps, conflicts = {}, {}, []
    for folder in dict.fromkeys([target, *folders]):
        output = Output(folder)
        found = {}
        for item in output.maps.load():
            found.setdefault(item["repo"], []).append(item)
        for record in output.projects.load():
            repo = record["repo"]
            if repo in projects:
                if (projects[repo]["maps"], projects[repo].get("cases")) != (record["maps"], record.get("cases")):
                    conflicts.append("%s: %s, and in %s: %s. Kept the first." % (repo, projects[repo]["maps"], folder, record["maps"]))
                continue
            projects[repo], maps[repo] = record, found.get(repo, [])
    output = Output(target)
    order = sorted(projects, key=lambda repo: projects[repo]["index"])
    for results, rows in ((output.projects, [projects[r] for r in order]), (output.maps, [m for r in order for m in maps[r]])):
        with open(results.path + ".part", "w") as sink:
            sink.writelines(json.dumps(row) + "\n" for row in rows)
        os.rename(results.path + ".part", results.path)
    print("%d projects" % len(order))
    for line in conflicts:
        print(line)
    if conflicts:
        raise SystemExit("%d projects had different answers on different machines" % len(conflicts))


def baselines(folders, start=0, count=0, listed=os.path.join(LAB, "open", "candidates.json")):
    """What the lab already built, of the projects in this list. A project on 15 or later is not ours."""
    with open(listed) as candidates:
        listed = json.load(candidates) if listed.endswith(".json") else [json.loads(line) for line in candidates]
    allowed = {(r["repo"], r["sha"]) for r in listed[start:start + count if count else None]}
    found = {}
    for folder in folders:
        for record in lab.Results(folder, "baseline").load():
            if record["status"] == lab.NOT_USABLE or (record["repo"], record["sha"]) not in allowed:
                continue
            if any(t["autoMapper"] and int(t["autoMapper"].split(".")[0]) < 15 for t in record["testProjects"]):
                found.setdefault(record["repo"], record)
    return sorted(found.values(), key=lambda r: (r["status"] != lab.GREEN, r["index"]))


def name_of(record, arguments):
    return record["repo"] + ("#apps" if arguments.apps else "")


def missed_profiles(output):
    return {r["repo"] for r in output.projects.load() if (r.get("profilesInSource") or 0) > sum(r.get("profiles", {}).values()) or not r["maps"].get("found")}


class Command:
    """The migration command, or the one that puts 14.0.0 in."""

    def __init__(self, folder, command):
        self.folder, self.command = folder, command

    def fill(self):
        return [{"{path}": "/work/repo", "{report}": "/results/report.json"}.get(part, part) for part in self.command]


def build_all(shared, kept, record, mover, noop=False):
    own = build_lane(shared, record, record, kept, OWN)
    record = {**record, "projects": own.get("projects")}
    stored = {"before": record["status"], "lanes": {OWN: own}}
    if not own["outputs"]:
        stored["lanes"][MOVED] = {"outputs": [], "problem": "not tried"}
        return stored
    stored["lanes"][MOVED] = {**own, "mapper": ["unchanged"]} if noop else {**move(shared, kept, record, mover), "command": mover.version}
    return stored


def move_again(shared, kept, record, mover, stored):
    """A move that gave nothing is kept too, and another version of the command may do better."""
    own, moved = stored["lanes"][OWN], stored["lanes"][MOVED]
    if moved["outputs"] or not own["outputs"] or moved.get("command") == mover.version:
        return False
    stored["lanes"][MOVED] = {**move(shared, kept, {**record, "projects": own.get("projects")}, mover), "command": mover.version}
    return True


def move(shared, kept, record, mover):
    """Moved by the migration command, or where that gives nothing to restore, by replacing the reference as text."""
    lane = build_lane(shared, record, record, kept, MOVED, mover)
    if lane["outputs"] or not lane["problem"].startswith(("move", "restore")):
        return lane
    by_text = build_lane(shared, record, record, kept, MOVED, Command(os.path.join(HERE, "to14"), FOURTEEN_MOVER + ["drop-in", mover.version]))
    return {**by_text, "movedAsText": lane["problem"]} if by_text["outputs"] else lane


def add_fourteen(shared, kept, record, stored):
    """The second control. It only settles whose a difference is, so it is built when there is one."""
    own = stored["lanes"][OWN]
    record = {**record, "projects": own.get("projects")}
    if FOURTEEN not in stored["lanes"] and any(v != "14.0.0" for v in own["mapper"]):
        why = []
        for more in ([], ["raise"]):
            fourteen = build_lane(shared, record, record, kept, FOURTEEN, Command(os.path.join(HERE, "to14"), FOURTEEN_MOVER + more))
            fourteen["raised"] = bool(more)
            if len(fourteen["outputs"]) == len(own["outputs"]) and fourteen.get("mapper") == ["14.0.0"]:
                break
            why.append(fourteen["problem"] or "it still resolves %s" % fourteen.get("mapper"))
            if "NU1202" not in why[-1]:
                fourteen = None
                break
        else:
            fourteen = None
        stored["fourteenDidNotBuild"] = why
        fourteen = fourteen or swap_in_fourteen(own, kept, shared.store)
        stored["lanes"][FOURTEEN] = fourteen


def one(shared, kept, runner, output, mover, record, arguments):
    started = time.monotonic()
    shared.enter()
    try:
        stored = kept.load(name_of(record, arguments))
        was_kept = stored is not None
        if stored is None:
            stored = build_all(shared, kept, record, mover)
            kept.save(name_of(record, arguments), stored)
        elif not arguments.noop and move_again(shared, kept, record, mover, stored):
            kept.save(name_of(record, arguments), stored)
        lanes = dict(stored["lanes"])
        if arguments.noop:
            lanes[MOVED] = {**lanes[OWN], "mapper": ["unchanged"], "problem": ""}
        elif lanes[MOVED].get("mapper") == [arguments.package_version]:
            lanes[MOVED] = only_on_the_drop_in(lanes[MOVED], kept)
        elif lanes[MOVED]["outputs"]:
            lanes[MOVED] = swap_drop_in(lanes[MOVED], kept, arguments.feed, arguments.package_version)
        result, maps = probe(runner, record, {**stored, "lanes": lanes})
        unsettled = [*maps, *result["configurations"]]
        if FOURTEEN not in lanes and any(m["verdict"] == compare.UNEXPLAINED for m in unsettled):
            add_fourteen(shared, kept, record, stored)
            kept.save(name_of(record, arguments), stored)
            result, maps = probe(runner, record, {**stored, "lanes": {**lanes, FOURTEEN: stored["lanes"][FOURTEEN]}})
        result["fourteenDidNotBuild"] = stored.get("fourteenDidNotBuild", [])
        if was_kept:
            say_what_is_lost(result, output.before(record["repo"]))
    except Exception as error:
        traceback.print_exc()
        result, maps = {"index": record["index"], "repo": record["repo"], "sha": record["sha"], "before": record["status"],
                        "maps": {}, "problems": ["harness: %s: %s" % (type(error).__name__, str(error)[:300])]}, []
    finally:
        shared.leave()
    result["seconds"] = round(time.monotonic() - started, 1)
    output.replace(result, maps)
    print("%s: %s%s [%ss]" % (record["repo"], dict(result["maps"]), " " + "; ".join(result["problems"])[:300] if result["problems"] else "",
                              result["seconds"]), flush=True)
    if sandbox.folder_size(kept.root) > KEPT_LIMIT:
        print("the kept builds are over their limit, so this one is not kept", flush=True)
        kept.forget(name_of(record, arguments))
        kept.clean()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for name in ("run", "again"):
        command = commands.add_parser(name)
        command.add_argument("--feed", required=True, help="folder with the packed drop-in and command, see pack.sh")
        command.add_argument("--package-version", required=True)
        command.add_argument("--results", default="open", help="folder under probe/results, or a path")
        command.add_argument("--start", type=int, default=0, help="first position in the list, from 0")
        command.add_argument("--count", type=int, default=0, help="how many positions from there, 0 for the rest")
        command.add_argument("--workers", type=int, default=1)
        command.add_argument("--only", help="projects whose name matches this")
        command.add_argument("--limit", type=int, default=0)
        command.add_argument("--noop", action="store_true", help="compare the project's own build with itself")
        command.add_argument("--apps", action="store_true", help="build applications whose profiles no test project reaches")
        command.add_argument("--baselines", nargs="+", default=[os.path.join(LAB, "results", "open")], help="result folders of the lab")
        command.add_argument("--list", default=os.path.join(LAB, "open", "candidates.json"), help="the projects, in the order that --start counts")
    commands.add_parser("summary").add_argument("--results", default="open")
    command = commands.add_parser("merge", help="joins result folders from several machines")
    command.add_argument("--results", default="open")
    command.add_argument("folders", nargs="+")
    arguments = parser.parse_args()
    if getattr(arguments, "apps", False):
        arguments.results += "-apps"
    if arguments.action == "summary":
        import summary
        summary.main(folder_of(arguments.results))
        return
    if arguments.action == "merge":
        merge(arguments.results, arguments.folders)
        return

    kept = Kept(paths.scratch("probe-kept"))
    shared = lab.Shared(arguments.feed)
    output = Output(arguments.results)
    try:
        runner = Runner(shared, kept, build_runner())
        if arguments.action == "run":
            done = {r["repo"] for r in output.projects.load()}
            records = [r for r in baselines(arguments.baselines, arguments.start, arguments.count, arguments.list) if r["repo"] not in done]
        else:
            records = [r for r in baselines(arguments.baselines, arguments.start, arguments.count, arguments.list) if kept.load(name_of(r, arguments))]
        if arguments.apps:
            missed = missed_profiles(Output(arguments.results[:-len("-apps")]))
            records = [{**r, "apps": True} for r in records if r["repo"] in missed]
        records = [r for r in records if not arguments.only or re.search(arguments.only, r["repo"])]
        mover = lab.Mover(argparse.Namespace(
            package_version=arguments.package_version, sabotage=False, feed=arguments.feed, mover=None,
            tool=os.path.join(arguments.feed, "Mapsicle.Migrate.%s.nupkg" % arguments.package_version)))
        with ThreadPoolExecutor(arguments.workers) as pool:
            list(pool.map(lambda record: one(shared, kept, runner, output, mover, record, arguments), records[:arguments.limit or None]))
    finally:
        shared.close()


if __name__ == "__main__":
    main()
