"""Totals over every project probed, and every difference on its own line."""
import json
import os
from collections import Counter

import compare


def load(path):
    if not os.path.exists(path):
        return []
    with open(path) as lines:
        return [json.loads(line) for line in lines if line.strip()]


def totals(projects, maps):
    verdicts, cases, profiles, reasons, kinds, configurations = (Counter() for _ in range(6))
    for project in projects:
        verdicts.update({k: v for k, v in project["maps"].items() if k != "found"})
        cases.update(project.get("cases", {}))
        profiles.update(project.get("profiles", {}))
        configurations.update(c["verdict"] for c in project.get("configurations", []))
        reasons.update(project.get("reasons", {}))
    for item in maps:
        for kind in {k for k in item.get("kinds", {}) if not k.startswith(compare.VERSION + ":")}:
            kinds[kind] += 1
    compared = sum(v for k, v in verdicts.items() if k != compare.NOT_COMPARED)
    only_text = sum(item["verdict"] in (compare.OURS, compare.UNEXPLAINED)
                    and all(k.endswith(": " + compare.MESSAGE) or k.startswith(compare.VERSION + ":") for k in item.get("kinds", {})) for item in maps)
    return {
        "projects": len(projects),
        "projectsWithMapsCompared": sum(any(v for k, v in p["maps"].items() if k not in ("found", compare.NOT_COMPARED)) for p in projects),
        "projectsWithADifference": sorted(p["repo"] for p in projects if p["maps"].get(compare.OURS) or p["maps"].get(compare.UNEXPLAINED)),
        "fourteen": dict(Counter(p.get("fourteen", "") for p in projects)),
        "profiles": dict(profiles),
        "profilesInSourceOfTheseProjects": sum(p.get("profilesInSource") or 0 for p in projects),
        "configurations": dict(configurations),
        "maps": {"found": sum(verdicts.values()), "compared": compared, **{v: verdicts[v] for v in (
            compare.IDENTICAL, compare.OURS, compare.UNEXPLAINED, compare.VERSION, compare.NOT_COMPARED)}},
        "mapsDifferentOnlyInTheTextOfAnError": only_text,
        "mapsWhereTheControlThrewInEveryCase": sum(p.get("alwaysThrew", 0) for p in projects),
        "cases": dict(cases),
        "casesWhereTheControlThrew": sum(p.get("casesWhereTheControlThrew", 0) for p in projects),
        "kindsOfDifferenceByMap": dict(kinds.most_common()),
        "whyMapsWereNotCompared": dict(reasons.most_common()),
        "problems": {p["repo"]: p["problems"] for p in projects if p.get("problems")},
    }


def main(folder):
    projects, maps = load(os.path.join(folder, "projects.jsonl")), load(os.path.join(folder, "maps.jsonl"))
    text = totals(projects, maps)
    text["differences"] = [{k: m.get(k) for k in ("repo", "configuration", "map", "verdict", "kinds")} for m in maps
                           if m["verdict"] in (compare.OURS, compare.UNEXPLAINED)]
    text["configurationDifferences"] = [{"repo": p["repo"], **c} for p in projects for c in p.get("configurations", [])
                                        if c["verdict"] in (compare.OURS, compare.UNEXPLAINED)]
    with open(os.path.join(folder, "summary.json"), "w") as sink:
        json.dump(text, sink, indent=2, ensure_ascii=False)
        sink.write("\n")
    print(json.dumps({k: v for k, v in text.items() if k not in ("differences", "configurationDifferences")}, indent=2, ensure_ascii=False))
    for item in text["differences"]:
        print("%s | %s | %s | %s" % (item["repo"], item["map"], item["verdict"], item["kinds"]))
    for item in text["configurationDifferences"]:
        print("%s | configuration %s | %s | %s" % (item["repo"], item["configuration"], item["verdict"], item["reason"]))
