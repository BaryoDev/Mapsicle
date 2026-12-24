"""What is done with a kept build that was moved before, on lanes written by hand.

    python3 compat-lab/probe/tests/test_kept_moves.py
"""
import json
import os
import sys
import tempfile
import unittest
import zipfile
from types import SimpleNamespace
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import probe  # noqa: E402

BUILT = [{"name": "App"}]


class KeptMoveTests(unittest.TestCase):
    def moved(self, moved, own=BUILT):
        """How often a kept project is moved again by version 2, and what is kept then."""
        stored = {"lanes": {probe.OWN: {"outputs": own, "projects": ["App.Tests"]}, probe.MOVED: moved}}
        with mock.patch.object(probe, "move", return_value={"outputs": BUILT}) as move:
            again = probe.move_again(None, None, {"repo": "a/b"}, SimpleNamespace(version="2"), stored)
        self.assertEqual(again, move.call_count == 1)
        return again, stored["lanes"][probe.MOVED]

    def test_a_move_that_gave_nothing_is_tried_again_with_another_version_of_the_command(self):
        for kept in ({"outputs": [], "problem": "move: exit code 4"}, {"outputs": [], "problem": "move: exit code 4", "command": "1"}):
            self.assertEqual((True, {"outputs": BUILT, "command": "2"}), self.moved(kept))

    def test_it_is_not_tried_again_with_the_same_version(self):
        self.assertFalse(self.moved({"outputs": [], "problem": "move: exit code 4", "command": "2"})[0])

    def test_a_move_that_was_built_is_kept(self):
        self.assertFalse(self.moved({"outputs": BUILT, "command": "1"})[0])

    def test_a_project_that_did_not_build_itself_is_not_moved(self):
        self.assertFalse(self.moved({"outputs": [], "problem": "not tried"}, own=[])[0])


class Files(dict):
    """Kept files, by their own content."""
    def read(self, name):
        return self[name]

    def add_bytes(self, data):
        self[data] = data
        return data


class OutputTests(unittest.TestCase):
    def folder_taken(self, *folders):
        """Which of these folders, each with a full build of the test project, is taken as the one its tests run in."""
        with tempfile.TemporaryDirectory() as repo:
            for folder in folders:
                os.makedirs(os.path.join(repo, "App.Tests", folder), exist_ok=True)
                for name in ("AutoMapper.dll", "App.Tests.deps.json", "App.Tests.runtimeconfig.json"):
                    open(os.path.join(repo, "App.Tests", folder, name), "w").close()
            project = SimpleNamespace(repo=repo, configuration="Debug")
            kept = SimpleNamespace(add_folder=lambda path: os.path.relpath(path, os.path.join(repo, "App.Tests")))
            found = probe.outputs(project, [{"project": "App.Tests/App.Tests.csproj", "framework": "net6.0"}], kept)
        return found[0]["files"]

    def test_a_committed_copy_below_the_output_folder_is_not_taken_for_it(self):
        self.assertEqual("bin/Debug/net6.0", self.folder_taken("bin/Debug/net6.0/coverage/build-output", "bin/Debug/net6.0"))

    def test_the_built_configuration_and_framework_go_before_a_shorter_path(self):
        self.assertEqual("bin/x64/Debug/net6.0", self.folder_taken("bin/Release/net6.0", "bin/Debug", "bin/x64/Debug/net6.0"))


class SwapTests(unittest.TestCase):
    def test_a_build_without_the_drop_in_is_left_out_and_said(self):
        with tempfile.TemporaryDirectory() as feed:
            for name in ("Mapsicle", "Mapsicle.Compat"):
                with zipfile.ZipFile(os.path.join(feed, name + ".2.nupkg"), "w") as package:
                    package.writestr("lib/net8.0/%s.dll" % name, "new " + name)
            kept = Files()

            def output(name, libraries):
                return {"project": name + ".csproj", "name": name,
                        "files": {name + ".deps.json": kept.add_bytes(json.dumps(libraries).encode()), "Mapsicle.dll": b"old"}}
            lane = {"outputs": [output("Web", ["lib/net8.0/Mapsicle.dll", "lib/net8.0/Mapsicle.Compat.dll"]), output("Cli", ["lib/net8.0/AutoMapper.dll"])], "problem": ""}
            swapped = probe.swap_drop_in(lane, kept, feed, "2")
        self.assertEqual(["Web"], [o["name"] for o in swapped["outputs"]])
        self.assertEqual((b"new Mapsicle", b"new Mapsicle.Compat"), tuple(swapped["outputs"][0]["files"][n] for n in ("Mapsicle.dll", "Mapsicle.Compat.dll")))
        self.assertIn("Cli.csproj", swapped["problem"])

    def test_a_new_move_that_still_loads_automapper_is_left_out_too(self):
        kept = Files()
        lane = {"outputs": [{"project": "Cli.csproj", "name": "Cli", "files": {"Cli.deps.json": kept.add_bytes(b'"lib/net8.0/AutoMapper.dll"')}}], "problem": "", "mapper": ["2"]}
        self.assertEqual({**lane, "outputs": [], "problem": "not on the drop-in: Cli.csproj"}, probe.only_on_the_drop_in(lane, kept))


GONE = "App.Tests.csproj: not looked at: exit code 140: Error: An assembly was not found"


class LostMapTests(unittest.TestCase):
    """A kept build still needs the shared package folder, and cannot start when a package is gone from it."""

    def test_the_reason_holds_the_text_after_a_line_that_only_says_error(self):
        text = "\nError:\n  An assembly specified in the application dependencies manifest (App.deps.json) was not found:\n    package: 'Some.Package', version: '1.0.0'\n    path: 'lib/net8.0/Some.Package.dll'\n"
        reason = probe.problem(SimpleNamespace(killed="", exit=140), text)
        self.assertEqual("exit code 140: Error: An assembly specified in the application dependencies manifest (App.deps.json) was not found: "
                         "package: 'Some.Package', version: '1.0.0' path: 'lib/net8.0/Some.Package.dll'", reason)

    def test_a_reason_that_stands_on_one_line_stays_as_it_is(self):
        text = "starts\nUnhandled exception. System.Exception: no\n   at Some.Method()\n"
        self.assertEqual("exit code 134: Unhandled exception. System.Exception: no", probe.problem(SimpleNamespace(killed="", exit=134), text))

    def again(self, before, found, *problems):
        result = {"repo": "a/b", "maps": {"found": found}, "problems": list(problems)}
        probe.say_what_is_lost(result, before)
        return result

    def test_fewer_maps_than_before_is_said_first(self):
        result = self.again({"maps": {"found": 24}}, 12, GONE)
        self.assertEqual(["12 of the 24 maps found before are missing, set the kept build aside and use run", GONE], result["problems"])

    def test_it_is_still_said_when_the_record_before_had_lost_them_already(self):
        first = self.again({"maps": {"found": 24}}, 12, GONE)
        self.assertEqual("12 of the 24 maps found before are missing, set the kept build aside and use run", self.again(first, 12, GONE)["problems"][0])

    def test_a_kept_build_that_cannot_start_is_said_when_the_number_before_is_not_known(self):
        for before in (None, {"maps": {}}):
            result = self.again(before, 12, GONE)
            self.assertEqual(["a kept build cannot start, so maps may be missing, set it aside and use run", GONE], result["problems"])

    def test_nothing_is_said_when_nothing_is_lost(self):
        self.assertEqual(["own: other"], self.again({"maps": {"found": 24}}, 24, "own: other")["problems"])
        self.assertEqual([], self.again({"maps": {"found": 24}}, 30)["problems"])
        self.assertEqual([GONE], self.again({"maps": {"found": 24}}, 24, GONE)["problems"])
        self.assertEqual([], self.again(None, 0)["problems"])


if __name__ == "__main__":
    unittest.main()
