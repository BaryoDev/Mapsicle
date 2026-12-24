"""python3 compat-lab/tests/test_verdict.py"""
import os
import sys
import unittest
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from lablib import verdict  # noqa: E402


def trx(rows, outcome="Completed", head=""):
    ids = {(kind, method): "id%d" % i for i, (kind, method, _, _) in enumerate(rows)}
    return ("""<?xml version="1.0"?>%s<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>%s</Results>
<TestDefinitions>%s</TestDefinitions><ResultSummary outcome="%s" /></TestRun>""" % (
        head,
        "".join('<UnitTestResult testId="%s" testName="%s" outcome="%s" />' % (ids[k, m], d, o) for k, m, d, o in rows),
        "".join('<UnitTest id="%s"><TestMethod className="%s" name="%s" /></UnitTest>' % (i, k, m) for (k, m), i in ids.items()),
        outcome)).encode()


def run(*rows):
    tests = verdict.Tests()
    tests.add_file("a.csproj", trx(rows))
    return tests


ONE = ("N.C", "One", "N.C.One", "Passed")
TWO = ("N.C", "Two", "N.C.Two", "Passed")


class VerdictTests(unittest.TestCase):
    def test_the_same_run_twice_agrees(self):
        stable, varying, disagree = verdict.compare_runs(run(ONE, TWO), run(ONE, TWO))
        self.assertEqual(({"a.csproj::N.C.One": 1, "a.csproj::N.C.Two": 1}, {}, []), (dict(stable), varying, disagree))

    def test_a_test_that_flips_or_vanishes_is_a_disagreement(self):
        flipped = TWO[:3] + ("Failed",)
        self.assertEqual(["a.csproj::N.C.Two"], verdict.compare_runs(run(ONE, TWO), run(ONE, flipped))[2])
        self.assertEqual(["a.csproj::N.C.Two"], verdict.compare_runs(run(ONE, TWO), run(ONE))[2])

    def test_two_cases_that_swap_outcomes_disagree_though_the_totals_match(self):
        a, b = ("N.C", "T", "N.C.T(1)"), ("N.C", "T", "N.C.T(2)")
        first = run(a + ("Passed",), b + ("Failed",))
        second = run(a + ("Failed",), b + ("Passed",))
        self.assertEqual(["a.csproj::N.C.T"], verdict.compare_runs(first, second)[2])

    def test_generated_names_are_compared_by_count(self):
        first = run(("N.C", "T", "N.C.T(id: 1f)", "Passed"), ("N.C", "T", "N.C.T(id: 2f)", "Passed"))
        second = run(("N.C", "T", "N.C.T(id: 3f)", "Passed"), ("N.C", "T", "N.C.T(id: 4f)", "Passed"))
        stable, varying, disagree = verdict.compare_runs(first, second)
        self.assertEqual(({}, {"a.csproj::N.C.T": 2}, []), (dict(stable), varying, disagree))
        self.assertEqual(([], []), verdict.compare_after(stable, varying, second))
        short = run(("N.C", "T", "N.C.T(id: 5f)", "Passed"))
        self.assertEqual(([], ["a.csproj::N.C.T"]), verdict.compare_after(stable, varying, short))

    def test_after_the_move_a_failure_and_a_missing_test_are_told_apart(self):
        stable, varying, _ = verdict.compare_runs(run(ONE, TWO), run(ONE, TWO))
        self.assertEqual(([], []), verdict.compare_after(stable, varying, run(ONE, TWO)))
        self.assertEqual((["a.csproj::N.C.Two"], []),
                         verdict.compare_after(stable, varying, run(ONE, TWO[:3] + ("Failed",))))
        self.assertEqual(([], ["a.csproj::N.C.Two"]), verdict.compare_after(stable, varying, run(ONE)))
        self.assertEqual((["a.csproj::N.C.Two"], []),
                         verdict.compare_after(stable, varying, run(ONE, TWO[:3] + ("NotExecuted",))))

    def test_one_of_two_cases_with_the_same_name_failing_is_noticed(self):
        stable, varying, _ = verdict.compare_runs(run(ONE, ONE), run(ONE, ONE))
        self.assertEqual({"a.csproj::N.C.One": 2}, dict(stable))
        self.assertEqual(["a.csproj::N.C.One"], verdict.compare_after(stable, varying, run(ONE, ONE[:3] + ("Failed",)))[0])

    def test_an_unknown_outcome_is_never_a_pass(self):
        tests = run(ONE[:3] + ("Inconclusive",), TWO[:3] + ("PassedButRunAborted",))
        self.assertEqual((0, 1, 1), tuple(tests.count(k) for k in ("passed", "failed", "skipped")))

    def test_a_result_file_that_declares_entities_is_refused(self):
        with self.assertRaises(ValueError):
            verdict.Tests().add_file("a", trx([ONE], head='<!DOCTYPE x [<!ENTITY a "b">]>'))

    def test_reasons_name_the_cause(self):
        for phase, line, reason in (
            ("restore", "/work/repo/a.csproj : error NU1101: Unable to find package X. [/lab/lab.sln]", "package needs a private or missing feed"),
            ("restore", "error NETSDK1045: The current .NET SDK does not support targeting .NET 11.0.", "needs a newer sdk"),
            ("build", "/work/repo/A.cs(1,2): error CS0103: The name 'x' does not exist [/work/repo/a.csproj]", "code does not compile"),
            ("build", 'error MSB3073: The command "npm install" exited with code 127.', "needs npm or node"),
            ("build", "error MSB3073: The command \"make\" exited with code 2.", "a build command failed"),
        ):
            found, text = verdict.classify(phase, "noise\n" + line)
            self.assertEqual("%s: %s" % (phase, reason), found)
            self.assertNotIn("/work/repo", text)
        self.assertEqual("build stopped by the time limit", verdict.classify("build", "x", "time limit")[0])


class RecheckTests(unittest.TestCase):
    """What ten more runs of both versions say about a project whose tests fail after the move."""

    def cause(self, watched, before, after):
        return verdict.recheck(watched, Counter(before), Counter(after))

    def test_a_test_the_original_failed_even_once_also_fails_without_the_move(self):
        cause, rows = self.cause(["a"], {"a": 1}, {"a": 6})
        self.assertEqual("also fails without the move", cause)
        self.assertEqual([{"test": "a", "failedBefore": 1, "failedAfter": 6, "cause": "also fails without the move"}], rows)

    def test_a_test_the_original_never_failed_only_fails_after_the_move(self):
        cause, rows = self.cause(["a"], {}, {"a": 10})
        self.assertEqual("only fails after the move", cause)
        self.assertEqual([{"test": "a", "failedBefore": 0, "failedAfter": 10, "cause": "only fails after the move"}], rows)

    def test_one_test_that_only_fails_after_the_move_decides_for_the_project(self):
        cause, rows = self.cause(["a", "b"], {"a": 4}, {"a": 5, "b": 10})
        self.assertEqual("only fails after the move", cause)
        self.assertEqual(["also fails without the move", "only fails after the move"], [r["cause"] for r in rows])

    def test_an_original_that_fails_some_other_test_excuses_nothing(self):
        self.assertEqual("only fails after the move", self.cause(["a"], {"b": 10}, {"a": 1})[0])

    def test_a_test_that_fails_in_neither_is_not_said_to_fail_only_after_the_move(self):
        cause, rows = self.cause(["a"], {"b": 10}, {"b": 10})
        self.assertEqual("did not fail again", cause)
        self.assertEqual([{"test": "a", "failedBefore": 0, "failedAfter": 0, "cause": "did not fail again"}], rows)
        self.assertEqual("did not fail again", self.cause(["a", "b"], {"b": 1}, {})[0])
        self.assertEqual("only fails after the move", self.cause(["a", "b"], {}, {"b": 1})[0])

    def test_nothing_to_look_at_is_not_an_excuse(self):
        self.assertEqual("only fails after the move", self.cause([], {}, {})[0])


if __name__ == "__main__":
    unittest.main()
