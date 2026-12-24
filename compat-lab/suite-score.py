#!/usr/bin/env python3
"""
Run AutoMapper 14.0.0's own tests against the genuine package and against the drop-in, and score the drop-in.

    python3 compat-lab/suite-score.py                   both runs, writes compat-lab/results/suite.json
    python3 compat-lab/suite-score.py --control-only    the genuine package alone
    python3 compat-lab/suite-score.py --check           both runs, then fail below the floor or on an
                                                        unexplained failure (this is the CI gate)
    python3 compat-lab/suite-score.py --find-exclusions rebuild does-not-compile.txt, then both runs
    python3 compat-lab/suite-score.py --against MagicMapper --find-exclusions
                                                        score another package, results/suite-<package>.json
    python3 compat-lab/suite-score.py --suite companions --check
                                                        the same for the tests of the companion packages

The score is: tests the genuine package passes here, and of those, how many the drop-in passes. A test that
does not compile against the drop-in, or that never ran because the process died, counts as failed.
"""
import argparse
import datetime
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
COMPANIONS = {
    "EnumMapping": "AutoMapper.Extensions.EnumMapping 4.1.0, commit f4760a50e2fe5cc8fb8e7cdd1a06fe9fffd662a8",
    "ExpressionMapping": "AutoMapper.Extensions.ExpressionMapping 8.0.0, commit b8b4900d4331d2bb42487484621b42649094fcc4",
    "Collection": "AutoMapper.Collection 11.0.0, commit eafbf005becf73f989e1b1c0d52e8699439f837c",
}
SUITES = {
    "automapper": {
        "folder": "Mapsicle.Compat.AutoMapper14Suite",
        "results": "suite.json",
        "title": "AutoMapper v14.0.0, commit bf76a5819e1bad7af7db5382bf0f3a0178048a15",
        "control": "AutoMapper 14.0.0",
        "projects": {
            "UnitTests": "UnitTests/AutoMapper.UnitTests.csproj",
            "DI.Tests": "DI.Tests/AutoMapper.DI.Tests.csproj",
            "IntegrationTests": "IntegrationTests/AutoMapper.IntegrationTests.csproj",
        },
    },
    "companions": {
        "folder": "Mapsicle.Compat.CompanionSuite",
        "results": "companions.json",
        "title": "; ".join(COMPANIONS.values()),
        "control": "the genuine package",
        "projects": {name: f"{name}/{name}.csproj" for name in COMPANIONS},
    },
}


def use(suite):
    """Points the script at one suite. Everything below works on that one."""
    global SUITE, UPSTREAM, EXCLUSIONS, KNOWN, FLOOR, RESULTS, PROJECTS, TITLE, CONTROL_NAME
    chosen = SUITES[suite]
    SUITE = ROOT / "tests" / chosen["folder"]
    UPSTREAM = SUITE / "upstream"
    EXCLUSIONS = SUITE / "does-not-compile.txt"
    KNOWN = SUITE / "KNOWN-FAILURES.md"
    FLOOR = SUITE / "floor.json"
    RESULTS = ROOT / "compat-lab" / "results" / chosen["results"]
    PROJECTS, TITLE, CONTROL_NAME = chosen["projects"], chosen["title"], chosen["control"]


use("automapper")
CONTROL, DROP_IN = "AutoMapper14", "Compat"
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
ENV = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en")


class Refused(Exception):
    """The measurement is not one, so there is no number to publish."""


def verify_upstream():
    lines = (SUITE / "upstream.sha256").read_text().splitlines()
    listed = {name: digest for digest, name in (line.split("  ", 1) for line in lines)}
    present = {p.relative_to(UPSTREAM).as_posix() for p in UPSTREAM.rglob("*.cs")}
    if present != set(listed):
        raise Refused(f"upstream files differ from upstream.sha256: {sorted(present ^ set(listed))[:5]}")
    for name, digest in listed.items():
        if hashlib.sha256((UPSTREAM / name).read_bytes()).hexdigest() != digest:
            raise Refused(f"upstream/{name} was edited; put the change in overrides/ and list it in the README")
    return len(listed)


def first_line(text):
    lines = [line.strip() for line in (text or "").splitlines() if line.strip()]
    return " ".join(lines[:4])[:300] if lines else "no message"


def read_trx(path):
    """Test name to (outcome, error, class). Raises rather than return an empty result."""
    path = pathlib.Path(path)
    if not path.exists():
        raise Refused(f"{path.name} was not written")
    if path.stat().st_size == 0:
        raise Refused(f"{path.name} is empty")
    try:
        root = ET.parse(path).getroot()
    except ET.ParseError as error:
        raise Refused(f"{path.name} is not a complete trx: {error}") from error
    classes = {
        test.get("id"): test.find("t:TestMethod", NS).get("className")
        for test in root.iterfind("t:TestDefinitions/t:UnitTest", NS)
    }
    tests = {}
    for result in root.iterfind("t:Results/t:UnitTestResult", NS):
        name = result.get("testName")
        if name in tests:
            raise Refused(f"{path.name} reports {name} twice, so a count by name would be wrong")
        message = result.find("t:Output/t:ErrorInfo/t:Message", NS)
        tests[name] = (
            result.get("outcome"),
            None if message is None else first_line(message.text),
            classes.get(result.get("testId"), ""),
        )
    if not tests:
        raise Refused(f"{path.name} holds no test results")
    return tests


def dotnet(*args, timeout=1200):
    return subprocess.run(["dotnet", *args], cwd=ROOT, env=ENV, text=True, timeout=timeout,
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT)


def compile_errors(output):
    pattern = re.compile(r"^\s*(?P<file>[^\s(][^(\n]*)\(\d+,\d+\): error (?P<code>[A-Z]+\d+): (?P<text>.*?)(?: \[.*\])?$", re.M)
    return [(m["file"], m["code"], m["text"]) for m in pattern.finditer(output)]


def properties(mapper, exclusions):
    return [f"-p:Mapper={mapper}"] + ([f"-p:ExclusionList={exclusions}"] if exclusions and mapper != CONTROL else [])


def build(project, mapper, exclusions):
    done = dotnet("build", str(SUITE / PROJECTS[project]), "-c", "Release", "-m:2", *properties(mapper, exclusions))
    return done.returncode == 0, done.stdout


def run(project, mapper, trx_dir, exclusions):
    trx = pathlib.Path(trx_dir) / f"{project}.{mapper}.trx"
    trx.unlink(missing_ok=True)
    built, output = build(project, mapper, exclusions)
    if not built:
        errors = compile_errors(output)
        detail = "; ".join(f"{pathlib.Path(f).name}: {c} {t}" for f, c, t in errors[:3]) or output[-600:]
        raise Refused(f"{project} does not build against {mapper} ({len(errors)} errors): {detail}")
    done = dotnet("test", str(SUITE / PROJECTS[project]), "-c", "Release", "--no-build",
                  *properties(mapper, exclusions),
                  "--logger", f"trx;LogFileName={trx.name}", "--results-directory", str(trx_dir))
    crash = re.search(r"Test host process crashed.*|active test run was aborted.*", done.stdout)
    return read_trx(trx), crash.group(0).strip() if crash else None


def find_exclusions(mapper, exclusions):
    """Drop files until the drop-in builds, remembering the first error each one gave."""
    excluded = {}
    exclusions.unlink(missing_ok=True)
    for project in PROJECTS:
        while True:
            built, output = build(project, mapper, exclusions)
            if built:
                break
            new = {}
            for file, code, text in compile_errors(output):
                path = pathlib.Path(os.path.normpath(SUITE / pathlib.Path(PROJECTS[project]).parent / file))
                if UPSTREAM in path.parents:
                    new.setdefault(path.relative_to(UPSTREAM).as_posix(), f"{code} {text}")
            new = {name: error for name, error in new.items() if name not in excluded}
            if not new:
                raise Refused(f"{project} does not build and no single upstream file is to blame: {output[-1500:]}")
            excluded.update(new)
            print(f"  {project}: {len(new)} more files do not compile, {len(excluded)} in all")
            exclusions.write_text("".join(f"{name}\n" for name in sorted(excluded)))
    return excluded


def file_of_class():
    """'Namespace.Outermost' to the upstream files that declare it."""
    found = {}
    for path in UPSTREAM.rglob("*.cs"):
        text = path.read_text(encoding="utf-8-sig")
        spaces = re.findall(r"^\s*namespace\s+([\w.]+)", text, re.M) or [""]
        for name in re.findall(r"\bclass\s+(\w+)", text):
            for space in spaces:
                found.setdefault(f"{space}.{name}", set()).add(path.relative_to(UPSTREAM).as_posix())
    return found


def known_failures():
    """Backticked test name or upstream file path in the first column, reason in the second."""
    reasons = {}
    if KNOWN.exists():
        for line in KNOWN.read_text().splitlines():
            match = re.match(r"^\|\s*`([^`]+)`\s*\|(.*)\|\s*$", line)
            if match and match[2].strip():
                reasons[match[1]] = match[2].strip()
    return reasons


def compare(control, drop_in, crash, excluded, sources):
    """The drop-in's failures among the tests the control passes: name, error, and the file if it did not compile."""
    failures = []
    for name, (outcome, _, test_class) in sorted(control.items()):
        if outcome != "Passed":
            continue
        got = drop_in.get(name)
        if got and got[0] == "Passed":
            continue
        if got:
            failures.append({"test": name, "error": got[1] or got[0]})
            continue
        files = sorted(sources.get(test_class.split("+")[0], set()) & set(excluded))
        if files:
            failures.append({"test": name, "file": files[0], "error": f"does not compile: {excluded[files[0]]}"})
        else:
            failures.append({"test": name, "error": f"never ran: {crash or 'no result was reported'}"})
    return failures


def check(report):
    problems = []
    floor = json.loads(FLOOR.read_text())
    reasons = known_failures()
    used = set()
    for name, project in report["projects"].items():
        for side in ("control", "dropIn"):
            passed, least = project[side]["passed"], floor[side][name]
            if passed < least:
                problems.append(f"{name}: {side} passes {passed}, the floor is {least}")
        for failure in project["dropIn"]["failures"]:
            key = next((k for k in (failure["test"], failure.get("file")) if k in reasons), None)
            if key:
                used.add(key)
            else:
                problems.append(f"no reason in KNOWN-FAILURES.md for {failure['test']}: {failure['error']}")
    problems += [f"KNOWN-FAILURES.md lists {key}, which does not fail" for key in sorted(set(reasons) - used)]
    return problems


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--control-only", action="store_true")
    parser.add_argument("--find-exclusions", action="store_true")
    parser.add_argument("--check", action="store_true")
    parser.add_argument("--suite", choices=SUITES, default="automapper")
    parser.add_argument("--against", default=DROP_IN, metavar="PACKAGE")
    options = parser.parse_args()
    use(options.suite)
    other = options.against != DROP_IN
    if other and options.check:
        parser.error("the floor and the known failures are the drop-in's own")
    exclusions = pathlib.Path(tempfile.gettempdir()) / f"exclusions-{options.against}.txt" if other else EXCLUSIONS
    results = RESULTS.with_name(f"suite-{options.against}.json") if other else RESULTS

    files = verify_upstream()
    excluded = {}
    if options.find_exclusions:
        excluded = find_exclusions(options.against, exclusions)
    elif exclusions.exists():
        reasons = known_failures()
        excluded = {name: reasons.get(name, "see does-not-compile.txt") for name in exclusions.read_text().split()}

    sources = file_of_class()
    report = {
        "suite": TITLE,
        "generated": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "scored": options.against,
        "targetFramework": "net10.0",
        "os": " ".join(os.uname()[i] for i in (0, 4)) if hasattr(os, "uname") else sys.platform,
        "upstreamFiles": files,
        "projects": {},
    }
    with tempfile.TemporaryDirectory(prefix="suite-score-") as trx_dir:
        for project in PROJECTS:
            control, crash = run(project, CONTROL, trx_dir, exclusions)
            if crash:
                raise Refused(f"{project}: the control run died: {crash}")
            entry = report["projects"][project] = {
                "control": {
                    "total": len(control),
                    "passed": sum(o == "Passed" for o, _, _ in control.values()),
                    "notPassing": [{"test": n, "outcome": o, "error": e}
                                   for n, (o, e, _) in sorted(control.items()) if o != "Passed"],
                }
            }
            print(f"{project}: {CONTROL_NAME} passes {entry['control']['passed']} of {len(control)}")
            if options.control_only:
                continue
            drop_in, crash = run(project, options.against, trx_dir, exclusions)
            failures = compare(control, drop_in, crash, excluded, sources)
            entry["dropIn"] = {
                "of": entry["control"]["passed"],
                "passed": entry["control"]["passed"] - len(failures),
                "failed": len(failures),
                "failedToCompile": sum("file" in f for f in failures),
                "hostCrash": crash,
                "failures": failures,
            }
            print(f"{project}: {options.against} passes {entry['dropIn']['passed']} of {entry['dropIn']['of']}")

    projects = report["projects"].values()
    report["control"] = {k: sum(p["control"][k] for p in projects) for k in ("total", "passed")}
    if not options.control_only:
        of, passed = (sum(p["dropIn"][k] for p in projects) for k in ("of", "passed"))
        if not of:
            raise Refused("the control passed nothing, so there is nothing to score against")
        report["score"] = {"passed": passed, "of": of, "percent": round(100 * passed / of, 2)}
        print(f"score: {passed} of {of} ({report['score']['percent']}%)")
    results.parent.mkdir(parents=True, exist_ok=True)
    results.write_text(json.dumps(report, indent=2) + "\n")

    if options.check:
        problems = check(report)
        for problem in problems:
            print(f"::error::{problem}")
        return 1 if problems else 0
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Refused as refusal:
        sys.exit(f"::error::no score: {refusal}")
