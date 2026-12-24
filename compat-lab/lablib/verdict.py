"""Turns result files and logs into the words DRAW-RULE.md uses."""
import re
import xml.etree.ElementTree as ElementTree
from collections import Counter, defaultdict

PASSED, FAILED, SKIPPED = "passed", "failed", "skipped"
OUTCOMES = {"Passed": PASSED, "PassedButRunAborted": FAILED, "Failed": FAILED, "Error": FAILED,
            "Timeout": FAILED, "Aborted": FAILED}
NAMESPACE = "{http://microsoft.com/schemas/VisualStudio/TeamTest/2010}"


class Tests:
    """Every test one run reported, as method to a count of (full name, outcome)."""

    def __init__(self):
        self.methods = defaultdict(Counter)

    def add_file(self, project, data):
        """Returns how the runner summed up. The file comes from the sandbox, so it is read with suspicion."""
        if b"<!DOCTYPE" in data[:4096] or b"<!ENTITY" in data:
            raise ValueError("a test result file declares entities")
        root = ElementTree.fromstring(data)
        owners = {}
        for definition in root.iter(NAMESPACE + "UnitTest"):
            method = definition.find(NAMESPACE + "TestMethod")
            if method is not None:
                owners[definition.get("id")] = (method.get("className", "").split(",")[0], method.get("name", ""))
        for result in root.iter(NAMESPACE + "UnitTestResult"):
            kind, method = owners.get(result.get("testId"), ("", ""))
            display = result.get("testName", "")
            name = display if kind and display.startswith(kind) else "%s.%s" % (kind, display)
            bare = method.split("(")[0]
            key = "%s::%s.%s" % (project, kind, bare.rsplit(".", 1)[-1] if bare.startswith(kind) else bare)
            self.methods[key][("%s::%s" % (project, name), OUTCOMES.get(result.get("outcome"), SKIPPED))] += 1
        summary = root.find(NAMESPACE + "ResultSummary")
        return summary.get("outcome", "") if summary is not None else "missing"

    def drop(self, project):
        for method in [m for m in self.methods if m.startswith(project + "::")]:
            del self.methods[method]

    def count(self, wanted, project=None):
        return sum(n for method, rows in self.methods.items() if project is None or method.startswith(project + "::")
                   for (_, outcome), n in rows.items() if outcome == wanted)


def compare_runs(first, second):
    """Returns (passed in both, methods whose test names change between runs, disagreements).

    Some test names hold a generated value, so the same test has a new name each run. Those are compared
    by how many cases of the method passed and failed.
    """
    stable, varying, disagree = Counter(), {}, []
    for method in sorted(set(first.methods) | set(second.methods)):
        a, b = first.methods.get(method, Counter()), second.methods.get(method, Counter())
        if a == b:
            for (name, outcome), n in a.items():
                if outcome == PASSED:
                    stable[name] += n
        elif _totals(a) == _totals(b):
            if _names(a) == _names(b):
                disagree.append(method)
            elif _totals(a)[PASSED]:
                varying[method] = _totals(a)[PASSED]
        else:
            disagree.append(method)
    return stable, varying, disagree


def _totals(rows):
    totals = Counter()
    for (_, outcome), n in rows.items():
        totals[outcome] += n
    return totals


def _names(rows):
    names = Counter()
    for (name, _), n in rows.items():
        names[name] += n
    return names


def compare_after(stable, varying, after):
    """Returns (failed, disappeared) among the tests that passed in both runs before the move."""
    now = defaultdict(Counter)
    for rows in after.methods.values():
        for (name, outcome), n in rows.items():
            now[name][outcome] += n
    failed, gone = [], []
    for name, n in stable.items():
        if now[name][PASSED] < n:
            (failed if sum(now[name].values()) >= n else gone).append(name)
    for method, n in varying.items():
        totals = _totals(after.methods.get(method, Counter()))
        if totals[PASSED] < n:
            (failed if sum(totals.values()) >= n else gone).append(method)
    return sorted(failed), sorted(gone)


WITHOUT_IT_TOO = "also fails without the move"
ONLY_AFTER_IT = "only fails after the move"
IN_NEITHER = "did not fail again"


def recheck(watched, failed_before, failed_after):
    """Returns (cause for the project, one row per watched test) from how many repeated runs each test failed in.

    One failure without the move is enough to say so for that test. The project only gets that cause when it
    holds for every watched test. A test that failed once and then in no run of either is rarer than the repeats
    can show, so nothing is said about its cause.
    """
    def cause(test):
        return WITHOUT_IT_TOO if failed_before[test] else ONLY_AFTER_IT if failed_after[test] else IN_NEITHER

    rows = [{"test": test, "failedBefore": failed_before[test], "failedAfter": failed_after[test],
             "cause": cause(test)} for test in watched]
    causes = {row["cause"] for row in rows}
    return next((c for c in (ONLY_AFTER_IT, IN_NEITHER, WITHOUT_IT_TOO) if c in causes), ONLY_AFTER_IT), rows


ERROR = re.compile(r"error\s*(?:[A-Za-z]+[0-9]+)?\s*:.*", re.I)

# First match wins, so the specific causes come before the general ones.
REASONS = [
    ("restore", "package needs a private or missing feed", r"NU1101|NU1301|NU1100"),
    ("restore", "package version not on nuget.org", r"NU1102|NU1103"),
    ("restore", "needs a newer sdk", r"NETSDK1045|NETSDK1209|requires a newer version of the \.NET SDK"),
    ("restore", "needs a workload", r"NETSDK1147|NETSDK1139"),
    ("restore", "sdk package not found", r"MSB4236|MSB4276"),
    ("restore", "package conflict", r"NU1605|NU1107|NU1202|NU1008|NU1010|NU1004|NU1403"),
    ("restore", "missing project file", r"MSB3202|MSB4019|MSB4025|NU1105"),
    ("build", "needs npm or node", r"\bnpm\b|\bnode(?:js)?\b(?=.*(?:not found|exited|install))|\byarn\b|\bpnpm\b|MSB3073.*(?:npm|node|yarn)"),
    ("build", "needs a workload", r"NETSDK1147"),
    ("build", "windows only", r"NETSDK1100|NETSDK1136|MSB4803|ResolveComReference|MC\d{4}|al\.exe"),
    ("build", "restores more packages while building", r"NU1101|NU1301"),
    ("build", "wrong letter case or missing file", r"CS2001|CS1566|MSB3202|MSB3030|MSB4019|CS0006"),
    ("build", "code does not compile", r"\b(?:CS|FS|BC|RZ|BL)\d{4}\b"),
    ("build", "a build command failed", r"MSB3073|MSB3075"),
]


def classify(phase, log, killed=""):
    """Returns (reason, one short line from the log)."""
    lines = [line.strip() for line in log.splitlines()]
    errors = [line for line in lines if ERROR.search(line)]
    if killed:
        return "%s stopped by the %s" % (phase, killed), shorten(errors[0] if errors else (lines or [""])[-1])
    for where, reason, pattern in REASONS:
        if where != phase:
            continue
        for line in errors:
            if re.search(pattern, line):
                return "%s: %s" % (phase, reason), shorten(line)
    return "%s: other" % phase, shorten(errors[0] if errors else next((line for line in reversed(lines) if line), ""))


def shorten(line):
    line = re.sub(r"\s*\[/[^\]]*\]\s*$", "", line).replace("/work/repo/", "")
    return line[:300]
