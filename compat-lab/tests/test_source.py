"""How a project is fetched, without the network. Run: python3 compat-lab/tests/test_source.py"""
import os
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from lablib import source

RECORD = {"repo": "someone/something", "sha": "0" * 40}
LISTED = '[submodule "lib"]\n\tpath = lib\n\turl = https://github.com/someone-else/lib.git\n'


class SubmoduleTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.target = folder.name
        subprocess.run(["git", "init", "-q", self.target], check=True)

    def started(self, listing):
        """The git commands after reading the listing, with the one that would use the network left out."""
        with open(os.path.join(self.target, ".gitmodules"), "w") as file:
            file.write(listing)
        real, seen = source._git, []

        def git(folder, *args, **options):
            if args[0] != "submodule":
                return real(folder, *args, **options)
            seen.append(args[:2])

        with mock.patch.object(source, "_git", git):
            source._submodules(self.target, RECORD)
        return seen

    def test_a_listing_that_names_no_submodule_is_not_a_failure(self):
        self.assertEqual(self.started(""), [])
        self.assertEqual(self.started('[submodule "lib"]\n\tpath = lib\n'), [])

    def test_a_listed_submodule_is_fetched(self):
        self.assertEqual(self.started(LISTED), [("submodule", "update")])

    def test_a_listing_git_cannot_read_is_still_a_failure(self):
        with self.assertRaises(source.SourceError):
            self.started('[submodule "lib\n')


class FetchTests(unittest.TestCase):
    def test_a_project_git_cannot_fetch_is_still_a_failure(self):
        real, tries = source._git, []

        def git(folder, *args, **options):
            if args[0] != "fetch":
                return real(folder, *args, **options)
            tries.append(args)
            return real(folder, "rev-parse", "--verify", "-q", "refs/heads/not-there")

        with tempfile.TemporaryDirectory() as folder, mock.patch.object(source, "_git", git):
            with self.assertRaises(source.SourceError):
                source.fetch(RECORD, os.path.join(folder, "repo"), folder)
            self.assertEqual(os.listdir(folder), ["repo"])
        self.assertEqual(len(tries), 3)


if __name__ == "__main__":
    unittest.main()
