"""Reads what the runner wrote for each build of a project and says, map by map, where the results differ.

Four runs are compared: the project's own AutoMapper twice (the second run only shows which values change by
themselves), AutoMapper 14.0.0, and the drop-in.
"""
import json
from collections import Counter

SAME, VALUE, THROWS, ERROR, MESSAGE = "same", "value", "throws or not", "error type", "error message"
SEVERITY = [THROWS, VALUE, ERROR, MESSAGE]

IDENTICAL, OURS, VERSION, UNEXPLAINED, NOT_COMPARED = (
    "identical", "different", "different as in 14", "different, no 14 to compare with", "not comparable")
HANGS = "does not come back"
NOT_THERE = ("System.MissingMethodException", "System.MissingFieldException", "System.MissingMemberException", "System.TypeLoadException")


class Run:
    """The cases of one run, by name. A case that ended the process is there too."""

    def __init__(self, data, ended=None):
        self.cases, self.done, self.trouble, self.library, self.stand_ins = {}, False, {}, None, 0
        self.ended, self.altered, self.faults, self.more = dict(ended or {}), {}, set(), []
        for line in data.split(b"\n"):
            if not line.strip():
                continue
            try:
                record = json.loads(line)
            except ValueError:
                continue    # half a line, written as the process ended
            if "id" in record:
                self.cases[record["id"]] = record
            elif "altered" in record:
                self.altered.setdefault(record["c"], set()).update(record["altered"])
                self.faults.update(record["faults"])
            elif record.get("done"):
                self.done, self.trouble, self.library = True, record["trouble"], record["library"]
                self.stand_ins = record["standIns"]
        for case, how in self.ended.items():
            self.cases[case] = {"id": case, "ended": how}


def lines(record):
    found = {}
    for line in record["v"]:
        path, _, value = line.partition("\t")
        while path in found:
            path += "'"
        found[path] = value
    return found


def throws(values):
    return "throws.type" in values


def differing(a, b, ignore):
    return [p for p in [*a, *(p for p in b if p not in a)] if a.get(p) != b.get(p) and p not in ignore]


def compare(left, right, ignore=frozenset()):
    """The kind of difference between two results, and the paths where they differ."""
    a, b = lines(left), lines(right)
    paths = differing(a, b, ignore)
    if not paths:
        return SAME, []
    if throws(a) != throws(b):
        return THROWS, ["throws.type", "throws.message"] if throws(a) or throws(b) else paths
    if throws(a):
        errors = [p for p in paths if p.startswith("throws")]
        if any(p.endswith(".type") for p in errors):
            return ERROR, errors
        rest = [p for p in paths if not p.startswith("throws")]
        return (VALUE, rest) if rest else (MESSAGE, errors)
    return VALUE, paths


def changing(first, second):
    """Paths whose value differs between two runs of the same build, or None when the whole result does."""
    a, b = lines(first), lines(second)
    if a.keys() != b.keys():
        return None
    return frozenset(p for p in a if a[p] != b[p])


def emptied(before, after):
    """Whether something that changes from run to run, such as a new Guid or the time, is not there at all afterwards."""
    if after is None:
        return True
    (kind, _, value), (own, _, long) = after.partition(" "), before.partition(" ")
    # A short number that changes can be zero by chance.
    return kind != own or value in ("", '""') or (value == "0" and len(long) > 3) or value.startswith(("00000000-0000-0000-0000-000000000000", "0001-01-01T00:00:00"))


def left_alone(run, case, path, value):
    """Whether a changing value is simply the one the existing object had, which mapping nothing onto it shows."""
    nothing = case.rsplit("/", 1)[0] + "/Null"
    old = usable(run, nothing) if "/existing/" in case and case != nothing else None
    return old is not None and lines(old).get(path) == value


def always_changing(control, others):
    """Paths whose value differs in one of the other runs, or None when a run has another result altogether."""
    found = [changing(control, other) if other else None for other in others]
    return None if None in found else frozenset().union(*found)


def still_there(changing_paths, control, result, ours, case):
    """The changing values that are there in the result as well. The others are compared like any value."""
    if not changing_paths or throws(lines(result)):
        return changing_paths
    before, after = lines(control), lines(result)
    return frozenset(p for p in changing_paths if emptied(before[p], before[p])
                     or not (emptied(before[p], after.get(p)) or left_alone(ours, case, p, after.get(p))))


def usable(run, case):
    record = run.cases.get(case) if run else None
    return record if record and "v" in record else None


def worded(path, own, theirs):
    """Whether two values can be one that .NET writes in another way in a newer version: an error message, or a time with a narrow space in one of them."""
    if own is None or theirs is None:
        return False
    if path.startswith("throws") and path.endswith("message"):
        return True
    return (own.startswith('System.String "') and theirs.startswith('System.String "') and "\u202f" in own + theirs
            and "".join(own.split()) == "".join(theirs.split()))


def one_case(case, first, second, fourteen, ours):
    """(verdict, reason or kind, paths, whether some values had to be left out)"""
    control = first.cases.get(case)
    if control is None:
        return NOT_COMPARED, "the control did not reach it", [], False
    if "skip" in control:
        return NOT_COMPARED, control["skip"], [], False
    result = ours.cases.get(case)
    if "ended" in control:
        how = "the control " + control["ended"]
        if result is not None and "ended" in result:
            if control["ended"] == result["ended"] == HANGS:
                return IDENTICAL, "", [], False
            how += ", and so did the drop-in"
        return NOT_COMPARED, how, [], False
    if result is None:
        return NOT_COMPARED, "the drop-in's run did not reach it", [], False
    if "ended" in result:
        other = fourteen.cases.get(case) if fourteen else None
        return (VERSION if other and "ended" in other else OURS if other else UNEXPLAINED), "the drop-in " + result["ended"], [], False
    if "skip" in result:
        return NOT_COMPARED, "only after the move: " + result["skip"], [], False
    again = usable(second, case)
    if again is None:
        return NOT_COMPARED, "the control's second run did not reach it", [], False
    ignore = always_changing(control, [again, *(usable(run, case) for run in second.more)])
    if ignore is None:
        return NOT_COMPARED, "the control gives another result each time", [], True
    ignore = still_there(ignore, control, result, ours, case)
    if control.get("src") == again.get("src") and control.get("src") != result.get("src"):
        return NOT_COMPARED, "the source object is not the same after the move", [], False
    kind, paths = compare(control, result, ignore)
    if kind == SAME:
        return IDENTICAL, "", [], bool(ignore)
    other = usable(fourteen, case)
    if other is None:
        return UNEXPLAINED, kind, paths, bool(ignore)
    # Where the project's own version only throws, its runs do not show which values change.
    ignore14 = always_changing(other, [usable(run, case) for run in fourteen.more])
    ignore14 = ignore if ignore14 is None else ignore | still_there(ignore14, other, result, ours, case)
    kind14, paths14 = compare(other, result, ignore14)
    if kind14 == SAME:
        return VERSION, kind, paths, bool(ignore)
    own, theirs, there = lines(control), lines(other), lines(result)
    if throws(own) != throws(there):
        return OURS, kind, paths14, bool(ignore)
    # Version 14 can run on a newer .NET than the project. Any other value has to be the one 14 gives, because
    # a result with some values of each version is one that neither of them gives.
    neither = [p for p in differing(theirs, there, ignore14) if own.get(p) != there.get(p) or not worded(p, own.get(p), theirs.get(p))]
    neither.sort(key=lambda p: own.get(p) == there.get(p))
    return (OURS if neither else VERSION), kind, neither or paths, bool(ignore)


def shown(run, case, paths):
    record = run.cases.get(case) if run else None
    if record is None:
        return None
    if "v" not in record:
        return record.get("skip") or record.get("ended")
    values = lines(record)
    if "throws.type" in values and "throws.type" not in paths:
        paths = ["throws.type", "throws.message", *paths]
    return {p: values.get(p, "(absent)")[:600] for p in paths[:6]}


def example(case, kind, paths, first, fourteen, ours):
    return {"case": case.split("/", 2)[-1], "kind": kind, "paths": len(paths),
            "own": shown(first, case, paths), "14": shown(fourteen, case, paths), "dropIn": shown(ours, case, paths)}


def cannot_load(run, case):
    """Whether the build asked for a member the library does not have, which says nothing about what the library does."""
    record = usable(run, case)
    return record is not None and lines(record).get("throws.type") in NOT_THERE


def one_configuration(index, first, second, fourteen, ours):
    """Whether the configuration builds, holds the same maps and is found valid or invalid for the same reasons."""
    case = "%d/build" % index
    if cannot_load(fourteen, case) and not cannot_load(first, case):
        fourteen = None
    verdict, reason, paths, _ = one_case(case, first, second, fourteen, ours)
    record = {"verdict": verdict, "reason": reason}
    if verdict not in (IDENTICAL, NOT_COMPARED):
        record["example"] = example(case, reason, paths, first, fourteen, ours)
    return record


def is_run(configuration):
    """One without maps, or with the same as an earlier one, is not run."""
    return not configuration["skipped"] or configuration["skipped"].startswith("it cannot be built")


def maps_in(plan):
    """How many maps have a verdict when every run succeeds."""
    return sum(len(c["maps"]) for c in plan["configurations"] if is_run(c))


def project(plan, first, second, fourteen, ours):
    """Every configuration and every map in the plan, each with one verdict."""
    configurations, maps = [], []
    by_map = {}
    for case in {**first.cases, **ours.cases}:
        parts = case.split("/", 2)
        if parts[1].isdigit():
            by_map.setdefault((int(parts[0]), int(parts[1])), []).append(case)
    # A configuration of which the moved run mapped anything was built. A map without a case there was not reached.
    built = {index for (index, _), cases in by_map.items() if any(c in ours.cases for c in cases)}
    for index, found in enumerate(plan["configurations"]):
        base = {"configuration": found["name"], "kind": found["kind"], "maps": len(found["maps"])}
        if not is_run(found):
            configurations.append({**base, "verdict": "not run", "reason": found["skipped"]})
            continue
        configurations.append({**base, **one_configuration(index, first, second, fourteen, ours)})
        if found["skipped"]:
            configurations[-1]["controlCannotBuild"] = found["skipped"]
        for number, pair in enumerate(found["maps"]):
            maps.append(one_map(found, pair, by_map.get((index, number), []), first, second, fourteen, ours,
                                None if index in built else configurations[-1]))
    return configurations, maps


def one_map(found, pair, cases, first, second, fourteen, ours, configuration):
    """The verdict of one map. The configuration is given only where the moved run could not build it."""
    record = {"map": pair["name"], "profile": pair["profile"], "configuration": found["name"]}
    if pair.get("open"):
        record["open"] = pair["open"]
    if pair["from"] is None:
        return {**record, "verdict": NOT_COMPARED, "reason": pair["open"]}
    if configuration and configuration["verdict"] in (OURS, VERSION, UNEXPLAINED):
        return {**record, "verdict": configuration["verdict"], "kinds": {"the configuration does not build": 1},
                "examples": [configuration.get("example")]}
    counts, kinds, reasons, examples = Counter(), Counter(), Counter(), {}
    partly = threw = answered = 0
    for case in cases:
        verdict, reason, paths, left_out = one_case(case, first, second, fourteen, ours)
        counts[verdict] += 1
        partly += left_out and verdict != NOT_COMPARED
        if verdict == NOT_COMPARED:
            reasons[reason] += 1
        else:
            control = usable(first, case)
            failed = control is not None and throws(lines(control))
            threw += failed
            answered += not failed and not case.endswith("/Null")
            if verdict != IDENTICAL:
                kinds[verdict + ": " + reason] += 1
                # A null source onto an existing object differs in nearly every map below 12, and hid the rest.
                examples.setdefault((verdict, reason, case.endswith("existing/Null")), example(case, reason, paths, first, fourteen, ours))
    compared = sum(counts.values()) - counts[NOT_COMPARED]
    verdict = next((v for v in (OURS, UNEXPLAINED, VERSION) if counts[v]), IDENTICAL if compared else NOT_COMPARED)
    record.update(verdict=verdict, cases=dict(counts), controlThrew=threw)
    stuck = [name for name, run in (("own", first), ("14", fourteen), ("dropIn", ours)) if run and any(run.ended.get(c) == HANGS for c in cases)]
    if stuck:
        record["doesNotComeBack"] = stuck
    if compared and not answered and not stuck:
        record["alwaysThrew"] = True
    if partly:
        record["casesWithChangingValues"] = partly
    if reasons:
        record["reason"] = reasons.most_common(1)[0][0]
        record["reasons"] = dict(reasons)
    if not cases:
        record["reason"] = "no run reached it"
    if kinds:
        record["kinds"] = dict(kinds)
        record["examples"] = list(examples.values())
    return record
