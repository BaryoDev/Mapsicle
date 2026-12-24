"""Which projects a move, a repeat or a recheck takes. Run: python3 compat-lab/tests/test_selection.py"""
import os
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

import run  # noqa: E402

FAIL = "test: tests that passed now fail"


class SelectionTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = folder.name

    def results(self, *rows, name="move"):
        results = run.Results(self.folder, name)
        for i, row in enumerate(rows):
            results.add({"index": i, "repo": "o/%d" % i, "sha": "s", "status": "passed", "reason": "", "before": "green",
                         "packageVersion": "1", "commit": "c", "finished": "2026-01-01T00:00:%02dZ" % i, **row})
        return results

    def test_a_resample_takes_the_oldest_passes_of_its_own_slice(self):
        results = self.results({}, {}, {}, {}, {})
        slice_of_three = {("o/%d" % i, "s") for i in (2, 3, 4)}
        done = run.already_moved(results, "2", 2, slice_of_three)
        self.assertEqual({("o/2", "s"), ("o/3", "s")}, slice_of_three - done)

    def test_a_resample_of_the_whole_list_takes_the_oldest_of_all(self):
        results = self.results({}, {}, {})
        everything = {("o/%d" % i, "s") for i in range(3)}
        self.assertEqual({("o/0", "s")}, everything - run.already_moved(results, "2", 1, everything))

    def test_only_moves_that_failed_by_tests_alone_are_rechecked(self):
        tests = {"status": "failed", "reason": FAIL, "testsNowFailing": 1, "testsGone": 0}
        results = self.results({}, tests, {**tests, "testsGone": 1}, {"status": "failed", "reason": "move: refused part of it"},
                               {**tests, "reason": "test: stopped by the time limit"})
        self.assertEqual(["o/1"], [r["repo"] for r in run.to_recheck(results, run.Results(self.folder, "recheck"), 10)])

    def test_a_recheck_is_done_once_for_each_version(self):
        moves = self.results({"status": "failed", "reason": FAIL, "testsNowFailing": 1, "testsGone": 0})
        done = run.Results(self.folder, "recheck")
        done.add({"repo": "o/0", "sha": "s", "packageVersion": "0", "commit": "c", "runs": 10})
        self.assertEqual(1, len(run.to_recheck(moves, done, 10)))
        done.add({"repo": "o/0", "sha": "s", "packageVersion": "1", "commit": "c", "runs": 10})
        self.assertEqual([], run.to_recheck(moves, done, 10))

    def test_a_cause_stands_next_to_the_failure_and_changes_no_total(self):
        self.results({"status": "green"}, name="baseline")
        moves = self.results({"status": "failed", "reason": FAIL, "error": "", "testsNowFailing": 1, "testsGone": 0, "mover": "m"})
        before = run.headline(self.folder, 350)
        rechecks = run.Results(self.folder, "recheck")
        rechecks.add({"repo": "o/0", "sha": "s", "packageVersion": "1", "commit": "c", "status": "rechecked",
                      "cause": "also fails without the move", "tests": [], "runs": 10})
        failures = run.failures(moves.latest().values(), rechecks.load())
        self.assertEqual("also fails without the move", failures[0]["recheck"])
        self.assertEqual(before, run.headline(self.folder, 350))
        self.assertEqual({"moved": 1, "passed": 0}, {k: before["green"][k] for k in ("moved", "passed")})

    def flaky_then_lucky(self, cause):
        self.results({"status": "green"}, name="baseline")
        moves = self.results({"status": "failed", "reason": FAIL, "error": "", "testsNowFailing": 1, "testsGone": 0, "mover": "m"})
        moves.add({**moves.load()[0], "status": "passed", "reason": "", "packageVersion": "2", "testsNowFailing": 0})
        run.Results(self.folder, "recheck").add({"repo": "o/0", "sha": "s", "packageVersion": "1", "commit": "c",
                                                 "status": "rechecked", "cause": cause, "tests": [], "runs": 10})
        return run.headline(self.folder, 350)["green"]["passed"]

    def test_a_lucky_pass_of_a_test_that_fails_at_random_stays_a_failure(self):
        self.assertEqual(0, self.flaky_then_lucky("also fails without the move"))

    def test_a_pass_after_a_failure_the_move_caused_counts(self):
        self.assertEqual(1, self.flaky_then_lucky("only fails after the move"))

    def test_a_cause_found_for_another_version_is_not_shown(self):
        moves = self.results({"status": "failed", "reason": FAIL, "error": ""})
        rechecks = run.Results(self.folder, "recheck")
        rechecks.add({"repo": "o/0", "sha": "s", "packageVersion": "0", "commit": "c", "status": "rechecked",
                      "cause": "also fails without the move", "tests": [], "runs": 10})
        self.assertNotIn("recheck", run.failures(moves.latest().values(), rechecks.load())[0])

    def test_a_test_that_failed_at_random_with_another_version_is_named_with_that_version(self):
        moves = self.results({"status": "failed", "reason": FAIL, "error": ""})
        rechecks = run.Results(self.folder, "recheck")
        other = {"repo": "o/0", "sha": "s", "packageVersion": "0", "commit": "c", "status": "rechecked", "reason": "",
                 "tests": [{"test": "T", "failedBefore": 3, "failedAfter": 4}], "runs": 10, "runsFinishedBefore": 10, "runsFinishedAfter": 10}
        rechecks.add({**other, "cause": "only fails after the move"})
        self.assertNotIn("recheckWithAnotherVersion", run.failures(moves.latest().values(), rechecks.load())[0])
        rechecks.add({**other, "cause": "also fails without the move", "packageVersion": "00"})
        shown = run.failures(moves.latest().values(), rechecks.load())[0]
        self.assertEqual("00: also fails without the move", shown["recheckWithAnotherVersion"])
        self.assertEqual(["T failed in 3 of 10 runs before the move and 4 of 10 after"], shown["recheckedTests"])


class StopTests(unittest.TestCase):
    """The open group stops at a number of green projects in list order. What was tested past it is extra."""

    def headline(self, statuses, order=None, stop=2):
        with tempfile.TemporaryDirectory() as folder:
            before, moves = run.Results(folder, "baseline"), run.Results(folder, "move")
            for i in order or range(len(statuses)):
                row = {"index": i, "repo": "o/%d" % i, "sha": "s"}
                before.add({**row, "status": statuses[i]})
                if statuses[i] != run.NOT_USABLE:
                    moves.add({**row, "before": statuses[i], "status": "passed" if i else "failed"})
            return run.headline(folder, stop)

    G, P, N = run.GREEN, run.PARTLY, run.NOT_USABLE

    def moved(self, found):
        return {k: (v["moved"], v["passed"]) for k, v in found.items() if isinstance(v, dict)}

    def test_what_comes_after_the_last_counted_green_is_extra(self):
        found = self.headline([self.G, self.P, self.N, self.G, self.P, self.G, self.G])
        self.assertEqual(3, found["stopsAtPosition"])
        self.assertEqual({"green": (2, 1), "partly green": (1, 1), "extra green": (2, 2), "extra partly green": (1, 1)},
                         self.moved(found))

    def test_list_order_decides_and_not_the_order_the_machines_finished_in(self):
        statuses = [self.G, self.P, self.N, self.G, self.P, self.G, self.G]
        self.assertEqual(self.headline(statuses), self.headline(statuses, order=[6, 5, 4, 3, 2, 1, 0]))

    def test_nothing_is_extra_before_the_number_is_reached(self):
        found = self.headline([self.G, self.P, self.G], stop=3)
        self.assertIsNone(found["stopsAtPosition"])
        self.assertEqual({"green": (2, 1), "partly green": (1, 1), "extra green": (0, 0), "extra partly green": (0, 0)},
                         self.moved(found))

    def test_a_position_nobody_tried_before_the_stop_is_counted_out_loud(self):
        found = self.headline([self.G, self.N, self.G, self.G], order=[0, 2, 3])
        self.assertEqual((2, 1), (found["stopsAtPosition"], found["positionsNotTriedBefore"]))


if __name__ == "__main__":
    unittest.main()
