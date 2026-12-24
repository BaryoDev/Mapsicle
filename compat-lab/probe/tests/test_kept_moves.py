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


if __name__ == "__main__":
    unittest.main()
