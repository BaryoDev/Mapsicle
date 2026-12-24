#!/usr/bin/env python3
"""Which faults of a mapper does the probe notice?

    python3 compat-lab/probe/faults.py <results name> [--commit HEAD] [--workers 1] [--only <pattern>]

Builds the drop-in of a commit with the faults below in it, each off until a variable names it, and runs the
projects whose builds `probe.py run` kept. The drop-in itself says which maps a fault applies to: a map is
exposed when the changed rule went into its own plan. A fault no map is exposed to is said to be so.
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import threading
from collections import Counter
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import compare  # noqa: E402
import probe  # noqa: E402
from kept import Kept  # noqa: E402
from lablib import paths  # noqa: E402

REPO = os.path.dirname(probe.LAB)
VERSION = "0.0.1-faults"
OFF, SURVEY = "none", "which apply"
PROJECTION, SILENT = "ProjectTo drops the last member", "AutoMapper itself throws for every source"
HELPER = """
namespace AutoMapper;

internal static class Fault
{
    private static readonly string s_on = Environment.GetEnvironmentVariable("PROBE_FAULT");
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Type, Type, string), bool> s_exposed = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TypeMap, TypeMap> s_plain = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TypeMap, object> s_copies = new();
    [ThreadStatic] private static Stack<TypePair> s_plans;

    static Fault() => AppDomain.CurrentDomain.SetData("probe.altered", s_exposed);

    // The copy without configuration is built inside the plan of another map, and what it lacks shows there.
    internal static void Enter(TypeMap map) => (s_plans ??= new()).Push(InPlan && s_copies.TryGetValue(map, out _) ? s_plans.Peek() : map.Types);
    internal static void Leave() => s_plans.Pop();
    internal static bool InPlan => s_plans is { Count: > 0 };

    internal static bool Hits(string name) => InPlan && Hits(name, s_plans.Peek());

    internal static bool Hits(string name, TypePair types)
    {
        if (s_on != name && s_on != "which apply") return false;
        s_exposed[(types.SourceType, types.DestinationType, name)] = true;
        return s_on == name;
    }

    /// <summary>Whether its configuration does more than say again what the names already say.</summary>
    internal static bool IsConfigured(TypeMap map)
    {
        if (map.HasTypeConverter || map.CustomConstruction || map.PathMaps.Count + map.BeforeMapActions.Count + map.AfterMapActions.Count
            + map.ValueTransformers.Count + map.IncludedMembersTypeMaps.Count > 0)
        {
            return true;
        }
        var plain = ByConvention(map).PropertyMaps;
        return map.PropertyMaps.Any(member =>
        {
            var same = plain.FirstOrDefault(other => other.DestinationName == member.DestinationName);
            return member.CanResolveValue != (same != null) || (member.CanResolveValue && (member.Condition != null || member.PreCondition != null || member.NullSubstitute != null
                || (member.IsResolveConfigured && !(same.SourceMembers.Length == 1 && same.SourceMembers[0].Name == member.SourceMember?.Name))));
        });
    }

    internal static bool SaysTheSame(IPropertyMapConfiguration member) =>
        string.Equals(member.SourceExpression?.SingleMember()?.Name, member.DestinationMember?.Name, StringComparison.OrdinalIgnoreCase);

    internal static TypeMap ByConvention(TypeMap map) => s_plain.GetValue(map, configured =>
    {
        TypeMap copy = new(configured.SourceType, configured.DestinationType, configured.Profile, null)
            { ConstructorMap = configured.ConstructorMap, PreserveReferences = configured.PreserveReferences, MaxDepth = configured.MaxDepth };
        s_copies.Add(copy, configured);
        return copy;
    });

    internal static Expression ButLast(Expression source, Type itemType)
    {
        var face = typeof(IEnumerable<>).MakeGenericType(itemType);
        return face.IsAssignableFrom(source.Type) && Hits("a list loses its last item")
            ? Expression.Call(typeof(Fault), nameof(Shorter), [itemType], Expression.Convert(source, face)) : source;
    }

    private static IEnumerable<T> Shorter<T>(IEnumerable<T> source)
    {
        var items = source.ToList();
        return items.Take(items.Count - 1);
    }
}
"""

PLANS, MODEL, SETUP = "Execution/TypeMapPlanBuilder.cs", "Model/TypeMap.cs", "Configuration/TypeMapConfiguration.cs"
# Where each fault goes: name, file, the text there now, the text instead.
CHANGES = [
    ("", PLANS, "    internal LambdaExpression Build()\n    {\n",
     "    internal LambdaExpression Build()\n    {\n        Fault.Enter(typeMap);\n        try { return BuildPlan(); }\n        finally { Fault.Leave(); }\n    }\n\n"
     "    private LambdaExpression BuildPlan()\n    {\n"),
    ("an enum to another enum gives zero", "Mappers/AutoMapperConversions.cs", "        if (CoreAgrees(sourceExpression.Type, enumType))\n",
     "        if (sourceExpression.Type != enumType && Fault.Hits(NAME))\n        {\n            return Default(enumType);\n        }\n"
     "        if (CoreAgrees(sourceExpression.Type, enumType))\n"),
    ("text to an enum gives zero", "Mappers/AutoMapperConversions.cs", "        return Condition(Equal(Property(sourceExpression, nameof(string.Length)), Constant(0)), Default(enumType),",
     "        if (Fault.Hits(NAME))\n        {\n            return Default(enumType);\n        }\n"
     "        return Condition(Equal(Property(sourceExpression, nameof(string.Length)), Constant(0)), Default(enumType),"),
    ("null goes into a collection as null", "Execution/ValueMapping.cs", "            if (allowsNull)\n", "            if (allowsNull || (isCollection && Fault.Hits(NAME)))\n"),
    ("the last member is skipped", PLANS,
     "        foreach (var propertyMap in typeMap.OrderedPropertyMaps().Where(propertyMap => propertyMap.CanResolveValue))\n",
     "        var skipped = typeMap.OrderedPropertyMaps().FindLast(candidate => candidate.CanResolveValue && candidate.CanBeSet && !typeMap.ConstructorParameterMatches(candidate.DestinationName));\n"
     "        skipped = skipped != null && Fault.Hits(NAME, typeMap.Types) ? skipped : null;\n"
     "        foreach (var propertyMap in typeMap.OrderedPropertyMaps().Where(propertyMap => propertyMap.CanResolveValue && propertyMap != skipped))\n"),
    ("nothing is flattened", MODEL, "        ApplyInheritance(configuration);\n",
     "        ApplyInheritance(configuration);\n        _propertyMaps.RemoveAll(member => member.CanResolveValue && !member.IsResolveConfigured && member.SourceMembers.Length > 1 && Fault.Hits(NAME, Types));\n"),
    ("flattening stops one level short", MODEL, "        ApplyInheritance(configuration);\n",
     "        ApplyInheritance(configuration);\n        _propertyMaps.RemoveAll(member => member.CanResolveValue && !member.IsResolveConfigured && member.SourceMembers.Length > 2 && Fault.Hits(NAME, Types));\n"),
    ("a condition is ignored", PLANS, "        if (memberMap.Condition is { } condition)\n",
     "        if (memberMap.Condition is { } condition && !Fault.Hits(NAME, typeMap.Types))\n"),
    ("a precondition is ignored", PLANS, "        return memberMap.PreCondition is { } preCondition\n",
     "        return memberMap.PreCondition is { } preCondition && !Fault.Hits(NAME, typeMap.Types)\n"),
    ("a nested object is mapped without its map's configuration", "Execution/ValueMapping.cs",
     "        if (configuration.ResolveTypeMap(types) is { } typeMap)\n        {\n",
     "        if (configuration.ResolveTypeMap(types) is { } typeMap)\n        {\n"
     "            if (Fault.InPlan && Fault.IsConfigured(typeMap) && Fault.Hits(NAME))\n            {\n                typeMap = Fault.ByConvention(typeMap);\n            }\n"),
    ("ReverseMap forgets what was configured", SETUP, "MemberConfigurations.Select(member => member.Reverse()).Where(member => member != null)",
     "MemberConfigurations.Select(member => member.Reverse() is { } reversed && (Fault.SaysTheSame(member) || !Fault.Hits(NAME, reverseMap.Types)) ? reversed : null).Where(member => member != null)"),
    ("ReverseMap forgets what was configured", SETUP, "ReverseMapExpression.TypeMapActions.Add(reverseMap =>\n    {\n",
     "ReverseMapExpression.TypeMapActions.Add(reverseMap =>\n    {\n        if (Fault.Hits(NAME, reverseMap.Types))\n        {\n            return;\n        }\n"),
    ("a derived object gets the map of its base", "MapperConfiguration.cs", "_resolvedMaps.AddIfMissing(new(derivedMap.SourceType, typeMap.DestinationType), derivedMap);",
     "_resolvedMaps.AddIfMissing(new(derivedMap.SourceType, typeMap.DestinationType), !_configuredMaps.ContainsKey(new(derivedMap.SourceType, typeMap.DestinationType)) && !_resolvedMaps.ContainsKey(new(derivedMap.SourceType, typeMap.DestinationType)) && Fault.Hits(NAME, typeMap.Types) ? typeMap : derivedMap);"),
    ("configuration of a base map is not inherited", MODEL, "    private void ApplyInheritedMap(TypeMap inherited)\n    {\n",
     "    private void ApplyInheritedMap(TypeMap inherited)\n    {\n        if (Fault.IsConfigured(inherited) && Fault.Hits(NAME, Types))\n        {\n            return;\n        }\n"),
    ("a type converter is not called", PLANS, "            return Lambda(converter.GetExpression(configuration, parameters).To(DestinationType), parameters);\n",
     "            return Lambda(Fault.Hits(NAME) ? _initialDestination : converter.GetExpression(configuration, parameters).To(DestinationType), parameters);\n"),
    ("a resolver class is not called", "Execution/ValueResolvers.cs", "        var typeMap = memberMap.TypeMap;\n",
     "        var typeMap = memberMap.TypeMap;\n        if (Fault.Hits(NAME, typeMap.Types))\n        {\n            return destinationMember;\n        }\n"),
    ("a value converter is not called", "Execution/ValueResolvers.cs", "        var sourceMemberType = InterfaceType.GenericTypeArguments[0];\n",
     "        var sourceMemberType = InterfaceType.GenericTypeArguments[0];\n        if (Fault.Hits(NAME, memberMap.TypeMap.Types))\n        {\n            return destinationMember;\n        }\n"),
    ("AfterMap is not run", PLANS, "        body.AddRange(typeMap.AfterMapActions.Select(RunAction));\n",
     "        if (typeMap.AfterMapActions.Count == 0 || !Fault.Hits(NAME, typeMap.Types))\n        {\n            body.AddRange(typeMap.AfterMapActions.Select(RunAction));\n        }\n"),
    ("a list loses its last item", "Mappers/CollectionMapper.cs", "        var addItems = Loops.ForEach(item, source, ", "        var addItems = Loops.ForEach(item, Fault.ButLast(source, sourceItemType), "),
    (PROJECTION, "QueryableExtensions/ProjectionBuilder.cs", "                foreach (var propertyMap in typeMap.PropertyMaps.Where(IsProjected))\n",
     "                var skipped = typeMap.PropertyMaps.LastOrDefault(IsProjected);\n                skipped = skipped != null && Fault.Hits(NAME, typeMap.Types) ? skipped : null;\n"
     "                foreach (var propertyMap in typeMap.PropertyMaps.Where(candidate => candidate != skipped && IsProjected(candidate)))\n"),
]
FAULTS = list(dict.fromkeys(name for name, *_ in CHANGES if name))


def pack(target, commit, version=VERSION):
    """The drop-in of a commit with every fault in it, in a feed folder."""
    tree = tempfile.mkdtemp()
    try:
        archive = subprocess.run(["git", "archive", commit], cwd=REPO, check=True, capture_output=True).stdout
        subprocess.run(["tar", "-x", "-C", tree], input=archive, check=True)
        home = os.path.join(tree, "src/Mapsicle.Compat")
        with open(os.path.join(home, "Fault.cs"), "w") as sink:
            sink.write(HELPER)
        for name, file, old, new in CHANGES:
            with open(os.path.join(home, file), encoding="utf-8-sig") as source:
                text = source.read()
            if text.count(old) != 1:
                raise SystemExit("the drop-in has changed where this fault goes: %s, %s" % (name, file))
            with open(os.path.join(home, file), "w") as sink:
                sink.write(text.replace(old, new.replace("NAME", json.dumps(name))))
        for name in ("Mapsicle", "Mapsicle.Compat"):
            done = subprocess.run(["dotnet", "pack", os.path.join(tree, "src", name, name + ".csproj"), "-c", "Release", "-o", target, "-m:2", "-v:q", "-nologo",
                                   "-p:Version=" + version, "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
                                   "-p:IncludeSymbols=false", "-p:TreatWarningsAsErrors=false"], capture_output=True, text=True)
            if done.returncode:
                raise SystemExit(done.stdout[-3000:])
    finally:
        shutil.rmtree(tree)


def subjects(runner, lanes):
    """Each output of a project with maps in it, with everything but the drop-in's run done."""
    seen = set(lanes["own"].get("seen", []))
    for output in lanes["own"]["outputs"]:
        plan, _ = runner.look(output, sorted(seen))
        if plan is None:
            continue
        seen.update(plan["assemblies"])
        others = {name: next((o for o in lanes[name]["outputs"] if o["project"] == output["project"]), None) for name in ("moved", "14") if name in lanes}
        if others.get("moved") and any(c["maps"] and not c["skipped"] for c in plan["configurations"]):
            fourteen = runner.run(others["14"], plan)[0] if others.get("14") else None
            yield plan, runner.run(output, plan)[0], runner.run(output, plan)[0], fourteen, others["moved"]


def failing_projections(own):
    """Maps that ProjectTo refuses for every source, as (configuration, map)."""
    found = {}
    for case, record in own.cases.items():
        parts = case.split("/")
        if len(parts) == 4 and parts[2] == "project" and "v" in record:
            found.setdefault((int(parts[0]), int(parts[1])), []).append(compare.throws(compare.lines(record)))
    return {number for number, failed in found.items() if all(failed)}


def noticed(plan, own, again, fourteen, ours):
    """For each map of each configuration: its place and what the probe says about it."""
    maps = iter(compare.project(plan, own, again, fourteen, ours)[1])
    for index, found in enumerate(plan["configurations"]):
        if found["skipped"]:
            for _ in range(len(found["maps"]) if found["skipped"].startswith("it cannot be built") else 0):
                next(maps)
            continue
        for number, _ in enumerate(found["maps"]):
            yield index, number, next(maps)


def shows(item, quiet):
    """Whether a map differs, and not just as it does with no fault on, which it can where there is no 14 to settle it."""
    return item["verdict"] in (compare.OURS, compare.UNEXPLAINED) and [item.get(k) for k in ("verdict", "cases", "kinds")] != [quiet.get(k) for k in ("verdict", "cases", "kinds")]


def one_project(runner, kept, feed, name, repo):
    with open(os.path.join(kept.root, name)) as source:
        lanes = json.load(source)["lanes"]
    return count(runner, kept, feed, lanes, repo) if lanes["moved"]["outputs"] else None


def count(runner, kept, feed, lanes, repo):
    """For each fault, the maps of one project that are exposed to it and those where the probe notices it."""
    lanes["moved"] = probe.swap_drop_in(lanes["moved"], kept, feed, VERSION)
    found = {fault: {"exposed": [], "noticed": [], "elsewhere": 0, "falseAlarms": []} for fault in (OFF, *FAULTS)}
    total = 0
    for plan, own, again, fourteen, moved in subjects(runner, lanes):
        refused = failing_projections(own)
        quiet = {}
        survey = runner.run(moved, plan, {"PROBE_FAULT": SURVEY})[0]
        for fault, record in found.items():
            if fault != OFF and fault not in survey.faults:
                continue
            ours = runner.run(moved, plan, {"PROBE_FAULT": fault})[0]
            for index, number, item in noticed(plan, own, again, fourteen, ours):
                total += fault == OFF
                differs = shows(item, quiet.get((index, number), {}))
                if fault == OFF:
                    quiet[index, number] = item
                silent = item.get("alwaysThrew") or (fault == PROJECTION and (index, number) in refused)
                label = "%s | %s%s" % (repo, item["map"], " | " + SILENT if silent else "")
                if item["map"] in ours.altered.get(index, ()):
                    record["exposed"].append(label)
                    if differs:
                        record["noticed"].append(label)
                else:
                    record["elsewhere"] += differs
                    if differs and fault == OFF:
                        record["falseAlarms"].append({"map": label, "kinds": item["kinds"], "examples": item["examples"]})
    return {"repo": repo, "maps": total, "faults": found}


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results")
    parser.add_argument("--commit", default="HEAD")
    parser.add_argument("--workers", type=int, default=1)
    parser.add_argument("--only")
    arguments = parser.parse_args()
    # Now, because HEAD can be another commit when the run ends.
    arguments.commit = subprocess.run(["git", "rev-parse", "--short", arguments.commit], cwd=REPO, check=True, capture_output=True, text=True).stdout.strip()
    shared = probe.lab.Shared()
    kept = Kept(paths.scratch("probe-kept"))
    lock = threading.Lock()
    done, failed = [], []
    shared.enter()
    try:
        with tempfile.TemporaryDirectory() as feed:
            pack(feed, arguments.commit)
            runner = probe.Runner(shared, kept, probe.build_runner())
            names = sorted(n for n in os.listdir(kept.root) if n.endswith(".json"))
            names = [n for n in names if not arguments.only or re.search(arguments.only, n)]

            def one(name):
                repo = name[:-5].replace("__", "/", 1)
                try:
                    result = one_project(runner, kept, feed, name, repo)
                except Exception as error:
                    failed.append("%s: %s: %s" % (repo, type(error).__name__, str(error)[:200]))
                    print("harness: " + failed[-1], flush=True)
                    return
                if result and result["maps"]:
                    with lock:
                        done.append(result)
                        print("%s: %d maps, %d of %d faults noticed that some map is exposed to" % (
                            repo, result["maps"], sum(bool(f["noticed"]) for f in result["faults"].values()),
                            sum(bool(f["exposed"]) for f in result["faults"].values())), flush=True)

            with ThreadPoolExecutor(arguments.workers) as pool:
                list(pool.map(one, names))
    finally:
        shared.leave()
        shared.close()
    report(arguments, sorted(done, key=lambda r: r["repo"]), failed)


def report(arguments, done, failed):
    summary = {"dropIn": arguments.commit, "projects": len(done), "maps": sum(r["maps"] for r in done), "projectsThatFailed": failed,
               "differencesWithNoFaultOn": [a for r in done for a in r["faults"][OFF]["falseAlarms"]], "faults": {}}
    print("\n%d projects, %d maps\n%-60s %8s %8s %11s %10s %10s" % (summary["projects"], summary["maps"], "fault", "exposed", "noticed", "never works", "projects", "elsewhere"))
    for fault in (OFF, *FAULTS):
        records = [(r["repo"], r["faults"][fault]) for r in done]
        exposed, seen = [m for _, f in records for m in f["exposed"]], [m for _, f in records for m in f["noticed"]]
        line = {"exposed": len(exposed), "noticed": len(seen), "projectsExposed": sum(bool(f["exposed"]) for _, f in records),
                "projectsNoticed": sum(bool(f["noticed"]) for _, f in records), "noticedInMapsAround": sum(f["elsewhere"] for _, f in records),
                "missed": sorted((Counter(exposed) - Counter(seen)).elements())}
        line["missedWhereAutoMapperItselfAlwaysThrows"] = sum(SILENT in m for m in line["missed"])
        summary["faults"][fault] = line
        print("%-60s %8s %8d %11d %4d of %-3d %9d" % (fault, len(exposed) or "none", len(seen), line["missedWhereAutoMapperItselfAlwaysThrows"], line["projectsNoticed"], line["projectsExposed"], line["noticedInMapsAround"]))
    folder = os.path.join(HERE, "results", arguments.results)
    os.makedirs(folder, exist_ok=True)
    with open(os.path.join(folder, "faults.json"), "w") as sink:
        json.dump(summary, sink, indent=1)


if __name__ == "__main__":
    main()
