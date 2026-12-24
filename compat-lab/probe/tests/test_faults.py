"""When a fault counts as noticed.

    python3 compat-lab/probe/tests/test_faults.py
"""
import os
import sys
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import compare  # noqa: E402
import faults  # noqa: E402


def item(verdict, **kinds):
    return {"verdict": verdict, "cases": {verdict: sum(kinds.values())}, "kinds": kinds}


class FaultTests(unittest.TestCase):
    def test_a_map_that_differs_without_a_fault_too_has_to_differ_in_another_way(self):
        quiet, always = item(compare.IDENTICAL), item(compare.UNEXPLAINED, value=1)
        self.assertTrue(faults.shows(always, quiet))
        self.assertFalse(faults.shows(always, always))
        self.assertTrue(faults.shows(item(compare.UNEXPLAINED, value=9), always))
        self.assertFalse(faults.shows(item(compare.VERSION, value=9), quiet))


if __name__ == "__main__":
    unittest.main(verbosity=2)
