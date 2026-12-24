"""The pipeline end to end on a small project of our own, with good and bad moves.

    python3 compat-lab/tests/test_pipeline.py

A move that breaks something has to be reported as broken. Without these a pass would mean little.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

import run  # noqa: E402
from lablib import paths  # noqa: E402

SHA = "0" * 40
NOOP = ("/usr/bin/python3.12 -I /mover/mover.py {path} {report}", os.path.join(HERE, "noop-mover"))


class PipelineTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        paths.prepare()
        cls.shared = run.Shared()
        cls.results = run.Results(tempfile.mkdtemp(prefix="results-", dir=paths.scratch("work")), "baseline")
        cls.before, cls.names = cls.baseline("fixture")

    @classmethod
    def tearDownClass(cls):
        cls.shared.close()
        shutil.rmtree(cls.results.folder)
        for name in os.listdir(paths.scratch("sources")):
            if name.startswith("compat-lab-test__"):
                os.unlink(paths.scratch("sources", name))

    @classmethod
    def baseline(cls, name, edits=()):
        """The source cache is filled by hand, so the project never has to exist on GitHub."""
        record = {"index": 0, "repo": "compat-lab-test/" + name, "sha": SHA, "testProjects": ["App.Tests/App.Tests.csproj"]}
        with tempfile.TemporaryDirectory(dir=paths.scratch("work")) as folder:
            shutil.copytree(os.path.join(HERE, "fixture"), folder, dirs_exist_ok=True)
            for path, old, new in edits:
                with open(os.path.join(folder, path)) as source:
                    text = source.read()
                assert old in text
                with open(os.path.join(folder, path), "w") as sink:
                    sink.write(text.replace(old, new, 1))
            subprocess.run(["tar", "-cf", paths.scratch("sources", "compat-lab-test__%s-%s.tar" % (name, SHA[:12])),
                            "-C", folder, "."], check=True)
        result = run.baseline_one(cls.shared, record, cls.results)
        names = None
        if result["status"] != run.NOT_USABLE:
            with open(cls.results.names_file(record)) as source:
                names = json.load(source)
        return result, names

    def move(self, command, folder, control=True):
        mover = run.Mover(argparse.Namespace(package_version="1.0.0", sabotage=False, feed=None, mover="x", mover_dir=folder))
        mover.command = command
        record = {"index": 0, "repo": "compat-lab-test/fixture", "sha": SHA}
        return run.move_one(self.shared, record, self.before, self.names, mover, control)

    def bad(self, how):
        return self.move(["/usr/bin/python3.12", "-I", "/mover/fixture_mover.py", how], HERE)

    def test_the_project_is_green_despite_its_pins_and_its_dead_feed(self):
        self.assertEqual("green", self.before["status"], self.before)
        self.assertEqual({"passed": 3, "failed": 0, "skipped": 0}, self.before["counts"])
        self.assertEqual("12.0.1", self.before["testProjects"][0]["autoMapper"])
        self.assertEqual({"App.Tests/App.Tests.csproj::MappingTests.Maps": 1,
                          "App.Tests/App.Tests.csproj::MappingTests.Runs_on_the_runtime_it_asks_for": 1},
                         self.names["passedInBoth"])
        self.assertEqual({"App.Tests/App.Tests.csproj::MappingTests.Has_a_new_name_each_run": 1},
                         self.names["casesWithChangingNames"])

    def test_a_move_that_changes_nothing_passes(self):
        result = self.move(NOOP[0].split(), NOOP[1])
        self.assertEqual("passed", result["status"], result)

    def test_leaving_automapper_behind_is_a_failure_outside_a_control(self):
        result = self.move(NOOP[0].split(), NOOP[1], control=False)
        self.assertEqual(("failed", "move: AutoMapper is still a dependency"), (result["status"], result["reason"]))

    def test_bad_moves_fail_for_the_right_reason(self):
        for how, reason in (
            ("refuse", "move: refused part of it"),
            ("remove a test", "test: tests disappeared"),
            ("break the mapping", "test: tests that passed now fail"),
            ("break the build", "build: code does not compile"),
            ("break the restore", "restore: package needs a private or missing feed"),
            ("hide the project", "restore: missing project file"),
        ):
            with self.subTest(how):
                result = self.bad(how)
                self.assertEqual(("failed", reason), (result["status"], result["reason"]), result)

    def test_a_recheck_does_not_excuse_a_move_that_broke_the_mapping(self):
        move = self.bad("break the mapping")
        mover = run.Mover(argparse.Namespace(package_version="1.0.0", sabotage=False, feed=None, mover="x", mover_dir=HERE))
        mover.command = ["/usr/bin/python3.12", "-I", "/mover/fixture_mover.py", "break the mapping"]
        result = run.recheck_one(self.shared, {**move, "packageVersion": "1.0.0", "commit": ""}, self.before, self.names, mover, 2)
        self.assertEqual(("rechecked", "only fails after the move"), (result["status"], result["cause"]), result)
        self.assertEqual((2, 2), (result["runsFinishedBefore"], result["runsFinishedAfter"]))
        self.assertEqual({(0, 2)}, {(t["failedBefore"], t["failedAfter"]) for t in result["tests"]})

    TEST = "App.Tests/MappingTests.cs"
    FACT = "    [Fact]\n    public void Extra() "

    def with_test(self, name, body):
        return self.baseline(name, [(self.TEST, "    [Fact]\n", self.FACT + body + "\n\n    [Fact]\n")])[0]

    def test_a_failing_test_makes_it_partly_green(self):
        result = self.with_test("partly", "=> new System.Net.Sockets.TcpClient().Connect(\"github.com\", 443);")
        self.assertEqual(("partly green", 1, 3), (result["status"], result["counts"]["failed"], result["passedInBoth"]))

    def test_runs_that_disagree_are_not_usable(self):
        result = self.with_test("flip", '{ Assert.False(System.IO.File.Exists("/work/seen")); System.IO.File.WriteAllText("/work/seen", ""); }')
        self.assertEqual(("not usable", "test: the two runs disagreed"), (result["status"], result["reason"]))

    def test_a_crash_is_not_a_pass(self):
        result = self.with_test("crash", '=> Environment.FailFast("gone");')
        self.assertEqual(("not usable", "test: no test project finished"), (result["status"], result["reason"]), result)

    def test_a_project_without_automapper_does_not_count(self):
        result, _ = self.baseline("without", [
            ("App/App.csproj", '<PackageReference Include="AutoMapper" Version="12.0.1" />', ""),
            ("App/Mapping.cs", "using AutoMapper;", ""),
            ("App/Mapping.cs", "new MapperConfiguration(c => c.CreateMap<Source, Target>()).CreateMapper().Map<Target>(source)",
             "new Target { Name = source.Name }")])
        self.assertEqual("test: AutoMapper is not in any test project that ran", result["reason"], result)


if __name__ == "__main__":
    unittest.main(verbosity=2)
