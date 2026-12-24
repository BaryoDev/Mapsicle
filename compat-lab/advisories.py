#!/usr/bin/env python3
"""
Run the deep-graph cases of tests/Mapsicle.Compat.Advisories, one process each, against one or more libraries.

    python3 compat-lab/advisories.py                       AutoMapper 14 and the drop-in
    python3 compat-lab/advisories.py --only Compat         one library, the rest of the file is kept
    python3 compat-lab/advisories.py --print               the table from the last results, runs nothing
    python3 compat-lab/advisories.py --deepest             how deep each case maps in full, in results/deepest.json

AutoMapper's advisories are public, so its results and the drop-in's are tracked in results/advisories.json.

Stacks: "main" is the main thread at `ulimit -s`, "1024" is the Windows default, "256" is a small worker thread.
A case is first run at 5 levels. If the library cannot do that, the deep runs say nothing about depth and the
case is reported as not supported.
"""
import argparse
import concurrent.futures
import datetime
import json
import os
import pathlib
import re
import resource
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
PROJECT = ROOT / "tests" / "Mapsicle.Compat.Advisories"
RESULTS = ROOT / "compat-lab" / "results" / "advisories.json"
DEEPEST = RESULTS.with_name("deepest.json")
PRIVATE = RESULTS.parent / "private" / "advisories.json"
PUBLISHED = ["AutoMapper", "Compat"]
LIBRARIES = ["AutoMapper", "Compat"]
FREE = {"MIT", "Apache-2.0"}
LEVELS = [30_000, 1_000_000]
STACKS = [("main", 0), ("1024", 1024), ("256", 256)]
DEEPEST_STACKS = [256, 1024, 8192]
TIMEOUT = 180
ENV = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_DbgEnableMiniDump="0",
           DOTNET_gcConcurrent="0", DOTNET_GCHeapHardLimit="0x100000000")


def program(library):
    return PROJECT / "bin" / library / "Release" / "net10.0" / "Mapsicle.Compat.Advisories.dll"


def package(library):
    """Id, version and licence, the licence read from the nuspec that was restored rather than assumed."""
    if library == "Compat":
        return {"id": "Mapsicle.Compat", "version": "this repository", "licence": "MIT"}
    versions = ET.parse(PROJECT / "Directory.Packages.props").getroot()
    version = next(v.get("Version") for v in versions.iter("PackageVersion") if v.get("Include") == library)
    home = pathlib.Path(os.environ.get("NUGET_PACKAGES", pathlib.Path.home() / ".nuget" / "packages"))
    nuspec = home / library.lower() / version / f"{library.lower()}.nuspec"
    licence = next((e.text for e in ET.parse(nuspec).getroot().iter() if e.tag.endswith("}license")), None)
    if licence not in FREE:
        sys.exit(f"::error::{library} {version} declares the licence {licence}, which is not on the list this may use")
    return {"id": library, "version": version, "licence": licence}


def execute(library, case, levels, stack):
    command = ["dotnet", str(program(library)), case, str(levels), str(stack)]
    try:
        done = subprocess.run(command, env=ENV, text=True, capture_output=True, timeout=TIMEOUT, errors="replace",
                              preexec_fn=lambda: resource.setrlimit(resource.RLIMIT_CORE, (0, 0)))
    except subprocess.TimeoutExpired:
        return {"outcome": "timed-out", "seconds": TIMEOUT}
    said = [json.loads(line) for line in done.stdout.splitlines() if line.startswith('{"phase"')]
    last = said[-1] if said else {"phase": "start"}
    if last["phase"] == "done" and done.returncode == 0:
        found, stops = last.get("found"), last.get("stopsAt")
        result = {k: v for k, v in last.items() if k != "phase" and v is not None}
        if last["outcome"] == "lost-data" and stops and found == stops:
            result["outcome"] = "stopped-where-configured"
        if last["outcome"] == "all-data" and stops and levels > stops:
            result["limitIgnored"] = True
        return result
    text = done.stderr + done.stdout
    cause = ("stack overflow" if "Stack overflow" in text else
             "out of memory" if re.search(r"[Oo]ut of memory|OutOfMemory", text) else
             (done.stderr.strip().splitlines() or ["no message"])[0][:200])
    code = done.returncode if done.returncode >= 0 else 128 - done.returncode  # as a shell reports a signal
    return {"outcome": "died", "exitCode": code, "during": last["phase"], "cause": cause}


def build(library):
    built = subprocess.run(["dotnet", "build", str(PROJECT), "-c", "Release", "-m:2", "-v", "q", f"-p:Mapper={library}"],
                           env=ENV, text=True, capture_output=True)
    if built.returncode:
        sys.exit(f"::error::{library} does not build:\n{built.stdout[-3000:]}")
    cases = subprocess.run(["dotnet", str(program(library)), "list"], env=ENV, text=True, capture_output=True, check=True)
    names = cases.stdout.split()
    if not names:
        sys.exit("::error::the program lists no cases")
    return names


def deepest(library, case, stack):
    """The most levels found to map in full, within 3 percent, or None where even LEVELS[0] times two does."""
    def fits(levels):
        return execute(library, case, levels, stack)["outcome"] in ("all-data", "stopped-where-configured")

    low, high = 5, LEVELS[0] * 2
    if not fits(low):
        sys.exit(f"::error::{library} does not map {case} at {low} levels")
    if fits(high):
        return None
    while high - low > max(2, low * 0.03):
        middle = (low + high) // 2
        low, high = (middle, high) if fits(middle) else (low, middle)
    return low


def measure_deepest(libraries, jobs):
    report = {"generated": now(), "levels": {}}
    for library in libraries:
        names = [name for name in build(library) if name != "cycle"]
        plan = [(name, stack) for name in names for stack in DEEPEST_STACKS]
        with concurrent.futures.ThreadPoolExecutor(jobs) as pool:
            found = pool.map(lambda p: deepest(library, *p), plan)
            report["levels"][library] = {name: {} for name in names}
            for (name, stack), levels in zip(plan, found):
                report["levels"][library][name][str(stack)] = levels
    return report


def now():
    return datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def measure(library, jobs):
    names = build(library)
    entry = {"package": package(library), "cases": {}}
    with concurrent.futures.ThreadPoolExecutor(jobs) as pool:
        shallow = dict(zip(names, pool.map(lambda c: execute(library, c, 5, 0), names)))
        works = {c for c, r in shallow.items()
                 if c == "cycle" or r["outcome"] in ("all-data", "stopped-where-configured")}
        plan = [(c, n, s) for c in names if c in works for n in ([1] if c == "cycle" else LEVELS) for s in STACKS]
        deep = pool.map(lambda p: execute(library, p[0], p[1], p[2][1]), plan)
        for case in names:
            entry["cases"][case] = {"at5Levels": shallow[case], "runs": []}
        for (case, levels, stack), result in zip(plan, deep):
            entry["cases"][case]["runs"].append({"levels": levels, "stack": stack[0], **result})
    return entry


def words(run):
    outcome = run["outcome"]
    if outcome == "died":
        return f"DIED {run['exitCode']}" + ("" if run["cause"] == "stack overflow" else f" ({run['cause'][:30]})")
    if outcome == "threw":
        return "threw " + run["exception"][-1].split(".")[-1]
    if outcome == "lost-data":
        return f"LOST {run['levels'] - run['found']:,} of {run['levels']:,}"
    if outcome == "stopped-where-configured":
        return f"stopped at {run['found']}, as set"
    if outcome == "all-data":
        return "all data" + (", limit ignored" if run.get("limitIgnored") else "")
    return outcome


def print_table(report):
    for library, entry in report["libraries"].items():
        info = entry["package"]
        print(f"\n## {info['id']} {info['version']} ({info['licence']})")
        for case, result in entry["cases"].items():
            if not result["runs"]:
                print(f"{case:38} not supported at 5 levels: {words(result['at5Levels'])}")
                continue
            for levels in dict.fromkeys(r["levels"] for r in result["runs"]):
                cells = " | ".join(f"{r['stack']}: {words(r)}" for r in result["runs"] if r["levels"] == levels)
                print(f"{case:38} {levels:>9,}  {cells}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--only", action="append", choices=LIBRARIES)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--print", action="store_true", dest="show")
    parser.add_argument("--deepest", action="store_true")
    options = parser.parse_args()

    if options.deepest:
        DEEPEST.write_text(json.dumps(measure_deepest(options.only or PUBLISHED, options.jobs), indent=1) + "\n")
        return

    reports = {path: json.loads(path.read_text()) if path.exists() else {"libraries": {}} for path in (RESULTS, PRIVATE)}
    if not options.show:
        soft, _ = resource.getrlimit(resource.RLIMIT_STACK)
        for library in options.only or PUBLISHED:
            print(f"running {library}", file=sys.stderr, flush=True)
            entry = measure(library, options.jobs)
            entry["generated"] = now()
            entry["mainStackKB"] = soft // 1024 if soft > 0 else "unlimited"
            path = RESULTS if library in PUBLISHED else PRIVATE
            libraries = reports[path]["libraries"]
            libraries[library] = entry
            reports[path]["libraries"] = {name: libraries[name] for name in LIBRARIES if name in libraries}
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(reports[path], indent=1) + "\n")
    for report in reports.values():
        print_table(report)


if __name__ == "__main__":
    main()
