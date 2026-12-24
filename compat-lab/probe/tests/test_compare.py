"""How two results are compared, on results written by hand.

    python3 compat-lab/probe/tests/test_compare.py
"""
import json
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import compare  # noqa: E402

CASE = "0/0/new/Plain"


def run(*lines, source="same"):
    return compare.Run(json.dumps({"id": CASE, "src": source, "v": list(lines)}).encode())


def verdict(first, second, fourteen, ours):
    return compare.one_case(CASE, first, second, fourteen, ours)[:2]


NOW, LATER, LAST = ("$.At\tSystem.DateTime 2026-01-01T00:00:0%d.0000000Z Utc" % n for n in (1, 2, 3))
NO_TIME = "$.At\tSystem.DateTime 0001-01-01T00:00:00.0000000 Unspecified"
NAME, OTHER = "$.Name\tSystem.String \"a\"", "$.Name\tSystem.String \"b\""


class CompareTests(unittest.TestCase):
    def test_a_value_that_always_changes_is_left_out(self):
        self.assertEqual(compare.IDENTICAL, verdict(run(NAME, NOW), run(NAME, LATER), None, run(NAME, LAST))[0])

    def test_the_rest_of_that_result_is_still_compared(self):
        self.assertEqual((compare.UNEXPLAINED, compare.VALUE), verdict(run(NAME, NOW), run(NAME, LATER), None, run(OTHER, LAST)))

    def test_a_value_that_always_changes_has_to_be_there(self):
        for gone in (run(NAME, NO_TIME), run(NAME), run(NAME, "$.At\tnull")):
            self.assertEqual((compare.UNEXPLAINED, compare.VALUE), verdict(run(NAME, NOW), run(NAME, LATER), None, gone))

    def test_a_value_that_seldom_changes_is_left_out_when_more_controls_show_it(self):
        again = run(NAME)
        self.assertEqual(compare.UNEXPLAINED, verdict(run(NAME), again, None, run(OTHER))[0])
        again.more = [run(NAME), run(OTHER)]
        self.assertEqual(compare.IDENTICAL, verdict(run(NAME), again, None, run(OTHER))[0])

    def test_version_14_settles_whose_a_difference_is(self):
        self.assertEqual(compare.VERSION, verdict(run(NAME), run(NAME), run(OTHER), run(OTHER))[0])
        self.assertEqual(compare.OURS, verdict(run(NAME), run(NAME), run(NAME), run(OTHER))[0])
        self.assertEqual(compare.UNEXPLAINED, verdict(run(NAME), run(NAME), None, run(OTHER))[0])


if __name__ == "__main__":
    unittest.main(verbosity=2)
