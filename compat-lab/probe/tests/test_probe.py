"""The probe on a small project of our own: it finds what is there, and it notices a change.

    python3 compat-lab/probe/tests/test_probe.py <feed> <version>

The feed is one made by compat-lab/pack.sh. A comparison that finds nothing would say little if it could not
find anything, so one test compares with a drop-in whose enum rule was changed on purpose.
"""
import argparse
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.dirname(HERE))

import compare  # noqa: E402
import faults  # noqa: E402
import probe  # noqa: E402
from kept import Kept  # noqa: E402
from lablib import paths  # noqa: E402

SHA = "%040x" % (os.getpid() << 112)   # its own, so that two runs do not share a saved source
FEED = VERSION = None
RECORD = {"index": 0, "repo": "compat-lab-test/probe-fixture", "sha": SHA, "status": "green", "sdk": "8.0.134", "configuration": "Debug",
          "testProjects": [{"project": "App.Tests/App.Tests.csproj", "framework": "net8.0", "several": False, "autoMapper": "12.0.1"}]}
LAST, LIST = "the last member is skipped", "a list loses its last item"
# A fault that did not show in a map like this one, because of what the probe put in or found there before.
ONCE_UNSEEN = [(LAST, "Draft -> Post"), (LAST, "Draft -> Note"), (LAST, "Draft -> Stamp"), (LAST, "ParcelDto -> Parcel"), (LAST, "Crate -> CrateDto"),
               (LIST, "HallDto -> Hall"), (LIST, "Shelf -> ShelfDto"), ("null goes into a collection as null", "Shelf -> ShelfDto"),
               ("a nested object is mapped without its map's configuration", "Cart -> CartDto")]
MAP = "MemberMap memberMap, Expression sourceExpression, Expression destExpression)"
# What the drop-in does with an enum that goes to another enum, and to the same one.
ENUM_RULES = [
    ("        if (CoreAgrees(sourceExpression.Type, enumType))", "        if (enumType != null) return Default(enumType);\n        if (CoreAgrees(sourceExpression.Type, enumType))"),
    (MAP + " =>\n        PropertyConversion.TryBuild(sourceExpression, sourceExpression.Type, destExpression.Type, (nested, _) => nested);",
     MAP + " =>\n        destExpression.Type.IsEnum ? Default(destExpression.Type) : PropertyConversion.TryBuild(sourceExpression, sourceExpression.Type, destExpression.Type, (nested, _) => nested);"),
]


def altered_feed(target):
    """The drop-in from this commit, except that every enum becomes zero."""
    tree = tempfile.mkdtemp()
    try:
        archive = subprocess.run(["git", "-C", REPO, "archive", "HEAD"], check=True, capture_output=True).stdout
        subprocess.run(["tar", "-x", "-C", tree], input=archive, check=True)
        path = os.path.join(tree, "src/Mapsicle.Compat/Mappers/AutoMapperConversions.cs")
        with open(path, encoding="utf-8-sig") as source:
            text = source.read()
        for old, new in ENUM_RULES:
            assert text.count(old) == 1, old
            text = text.replace(old, new)
        with open(path, "w") as sink:
            sink.write(text)
        for name in ("Mapsicle", "Mapsicle.Compat"):
            subprocess.run(["dotnet", "pack", os.path.join(tree, "src", name, name + ".csproj"), "-c", "Release", "-o", target, "-m:2", "-v:q", "-nologo",
                            "-p:Version=" + VERSION, "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false",
                            "-p:IncludeSymbols=false", "-p:TreatWarningsAsErrors=false"], check=True, stdout=subprocess.DEVNULL)
    finally:
        shutil.rmtree(tree)


class ProbeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        paths.prepare()
        cls.shared = probe.lab.Shared(FEED)
        cls.kept = Kept(tempfile.mkdtemp(prefix="p%d-" % os.getpid(), dir=paths.scratch("work")))
        cls.saved = paths.scratch("sources", "compat-lab-test__probe-fixture-%s.tar" % SHA[:12])
        subprocess.run(["tar", "-cf", cls.saved, "-C", os.path.join(HERE, "fixture"), "."], check=True)
        cls.runner = probe.Runner(cls.shared, cls.kept, probe.build_runner())
        mover = probe.lab.Mover(argparse.Namespace(package_version=VERSION, sabotage=False, feed=FEED, mover=None,
                                                   tool=os.path.join(FEED, "Mapsicle.Migrate.%s.nupkg" % VERSION)))
        cls.shared.enter()
        cls.stored = probe.build_all(cls.shared, cls.kept, RECORD, mover)
        probe.add_fourteen(cls.shared, cls.kept, RECORD, cls.stored)
        cls.result, cls.maps = cls.probe()

    @classmethod
    def tearDownClass(cls):
        cls.shared.leave()
        cls.shared.close()
        cls.kept.remove()
        os.unlink(cls.saved)

    @classmethod
    def probe(cls, **lanes):
        return probe.probe(cls.runner, RECORD, {**cls.stored, "lanes": {**cls.stored["lanes"], **lanes}})

    def verdicts(self, maps):
        return {m["map"].replace("App.", ""): m["verdict"] for m in maps}

    def test_every_build_is_the_one_it_should_be(self):
        lanes = self.stored["lanes"]
        self.assertEqual(["", "", ""], [lanes[n]["problem"] for n in ("own", "14", "moved")], lanes)
        self.assertEqual([["12.0.1"], ["14.0.0"], [VERSION]], [lanes[n]["mapper"] for n in ("own", "14", "moved")])
        self.assertTrue(self.result["dropInLoaded"][0].startswith("Mapsicle.Compat " + VERSION), self.result["dropInLoaded"])

    def test_profiles_are_found_and_the_one_that_cannot_be_made_is_counted(self):
        self.assertEqual({"as is": 2, "with stand-ins": 1, "not made": 1}, dict(self.result["profiles"]))
        self.assertEqual(["App.Refuses: InvalidOperationException: no profile today"], self.result["profilesNotMade"])
        self.assertEqual(1, self.result["attributesNotScanned"])

    def test_maps_in_profiles_in_code_and_between_open_types_are_found(self):
        self.assertEqual({"Buyer -> BuyerDto", "Chain -> Chain", "Line -> LineDto", "LineDto -> Line", "Order -> OrderDto",
                          "Point -> PointDto", "Box`1<Buyer> -> BoxDto`1<BuyerDto>", "Fatal -> Marked", "Marked -> Fatal",
                          "Person -> PersonDto", "PersonDto -> Person", "City -> System.String", "Pet -> PetDto", "Dog -> DogDto",
                          "Draft -> Post", "Draft -> Note", "Draft -> Stamp", "HallDto -> Hall", "ShowDto -> Show", "Shelf -> ShelfDto",
                          "Jar -> JarDto", "ParcelDto -> Parcel", "Cart -> CartDto", "CartLine -> CartLineDto", "Crate -> CrateDto", "Cart -> Tables",
                          "Waiting -> WaitingDto", "Paper -> PaperDto"},
                         set(self.verdicts(self.maps)))

    def test_values_that_change_by_themselves_are_left_out_and_the_rest_is_compared(self):
        order = next(m for m in self.maps if m["map"].startswith("App.Order"))
        self.assertGreater(order["casesWithChangingValues"], 5)
        self.assertGreater(order["cases"][compare.IDENTICAL], 5)

    def test_a_project_the_command_leaves_alone_is_compared_all_the_same(self):
        refuses = probe.Command(HERE, ["/usr/bin/python3.12", "-c", "raise SystemExit(4)"])
        refuses.version = VERSION
        lane = probe.move(self.shared, self.kept, RECORD, refuses)
        self.assertEqual(("", [VERSION], 1), (lane["problem"], lane.get("mapper"), len(lane["outputs"])))
        self.assertTrue(lane["movedAsText"].startswith("move: exit code 4"), lane["movedAsText"])
        result, _ = self.probe(moved=lane)
        self.assertEqual(self.result["maps"], result["maps"])

    def test_a_table_without_an_order_of_its_own_is_written_the_same_each_time(self):
        tables = next(m for m in self.maps if m["map"] == "App.Cart -> App.Tables")
        self.assertEqual((compare.IDENTICAL, None, None), (tables["verdict"], tables.get("reasons"), tables.get("casesWithChangingValues")), tables)

    def test_an_object_that_throws_when_asked_for_its_text_does_not_end_the_run(self):
        self.assertEqual(compare.IDENTICAL, self.verdicts(self.maps)["Cart -> Tables"])

    def test_a_list_of_its_own_kind_is_made_with_an_end(self):
        paper = next(m for m in self.maps if m["map"] == "App.Paper -> App.PaperDto")
        self.assertEqual((compare.IDENTICAL, None), (paper["verdict"], paper.get("reasons")), paper)

    def test_a_map_that_ends_the_process_is_reported_and_the_run_goes_on(self):
        fatal = next(m for m in self.maps if m["map"] == "App.Fatal -> App.Marked")
        self.assertTrue(any("ends the process" in r for r in fatal["reasons"]), fatal)
        self.assertGreater(next(m for m in self.maps if m["map"] == "App.Marked -> App.Fatal")["cases"][compare.IDENTICAL], 20)

    def probe_while(self, waits):
        """With a short limit, so that a map that takes up the whole time leaves none for the next."""
        limit, probe.RUN_SECONDS = probe.RUN_SECONDS, 150
        self.runner.variables = {"FIXTURE_WAITS": waits, "PROBE_SLOWEST": "6"}
        try:
            maps = self.probe()[1]
        finally:
            probe.RUN_SECONDS, self.runner.variables = limit, {}
        others, waiting = self.verdicts(maps), next(m for m in maps if m["map"] == "App.Waiting -> App.WaitingDto")
        del others["Waiting -> WaitingDto"]
        self.assertEqual({k: v for k, v in self.verdicts(self.maps).items() if k in others}, others)
        return waiting

    def test_a_map_that_comes_back_in_no_build_is_the_same_and_takes_no_time_from_the_next(self):
        waiting = self.probe_while("all")
        self.assertEqual((compare.IDENTICAL, ["own", "14", "dropIn"]), (waiting["verdict"], waiting.get("doesNotComeBack")), waiting)

    def test_a_map_that_comes_back_in_every_build_but_the_moved_one_is_a_difference(self):
        waiting = self.probe_while("Mapsicle.Compat")
        self.assertEqual((compare.OURS, ["dropIn"]), (waiting["verdict"], waiting.get("doesNotComeBack")), waiting)
        self.assertEqual({compare.OURS + ": the drop-in does not come back": 2}, waiting["kinds"])

    def test_a_build_compared_with_itself_has_no_difference(self):
        result, maps = self.probe(moved=self.stored["lanes"]["own"])
        self.assertEqual({compare.IDENTICAL, compare.NOT_COMPARED} & set(self.verdicts(maps).values()), set(self.verdicts(maps).values()), result)
        self.assertGreater(result["cases"][compare.IDENTICAL], 150)

    def test_a_drop_in_with_a_changed_enum_rule_is_noticed(self):
        with tempfile.TemporaryDirectory() as feed:
            altered_feed(feed)
            lane = probe.swap_drop_in(self.stored["lanes"]["moved"], self.kept, feed, VERSION)
            _, maps = self.probe(moved=lane)
        before, after = self.verdicts(self.maps), self.verdicts(maps)
        self.assertEqual(compare.OURS, after["Order -> OrderDto"])
        self.assertEqual({k: v for k, v in before.items() if "Order" not in k and "Buyer" not in k},
                         {k: v for k, v in after.items() if "Order" not in k and "Buyer" not in k})
        order = next(m for m in maps if m["map"].startswith("App.Order"))
        self.assertTrue(any(".State" in e["own"] for e in order["examples"] if e["own"]), order)

    def test_every_fault_is_noticed_in_a_map_exposed_to_it(self):
        with tempfile.TemporaryDirectory() as feed:
            faults.pack(feed, "HEAD")
            found = faults.count(self.runner, self.kept, feed, dict(self.stored["lanes"]), "fixture")["faults"]
        self.assertEqual([], found[faults.OFF]["exposed"] + found[faults.OFF]["falseAlarms"])
        self.assertEqual({f: True for f in faults.FAULTS}, {f: bool(found[f]["noticed"]) for f in faults.FAULTS}, found)
        seen = {(fault, label.split(" | ")[1].replace("App.", "")) for fault in faults.FAULTS for label in found[fault]["noticed"]}
        self.assertEqual([], [pair for pair in ONCE_UNSEEN if pair not in seen])


if __name__ == "__main__":
    if len(sys.argv) < 3:
        sys.exit(__doc__)
    FEED, VERSION = os.path.abspath(sys.argv[1]), sys.argv[2]
    unittest.main(argv=sys.argv[:1], verbosity=2)
