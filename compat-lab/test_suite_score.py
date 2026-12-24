"""python3 -m unittest compat-lab/test_suite_score.py: the score must refuse to exist without a measurement."""
import importlib.util
import json
import pathlib
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("suite_score", pathlib.Path(__file__).with_name("suite-score.py"))
score = importlib.util.module_from_spec(spec)
spec.loader.exec_module(score)

TRX = """<?xml version="1.0"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>{results}</Results>
  <TestDefinitions>{definitions}</TestDefinitions>
</TestRun>"""


def trx(**outcomes):
    return TRX.format(
        results="".join(
            f'<UnitTestResult testId="{n}" testName="N.{n}.Runs" outcome="{o}"><Output><ErrorInfo><Message>\n  boom\n'
            f"</Message></ErrorInfo></Output></UnitTestResult>" for n, o in outcomes.items()),
        definitions="".join(
            f'<UnitTest id="{n}"><TestMethod className="N.{n}" name="Runs" /></UnitTest>' for n in outcomes))


class ReadTrx(unittest.TestCase):
    def read(self, text):
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "run.trx"
            if text is not None:
                path.write_text(text)
            return score.read_trx(path)

    def refuses(self, text, reason):
        with self.assertRaisesRegex(score.Refused, reason):
            self.read(text)

    def test_a_missing_file_is_refused(self):
        self.refuses(None, "was not written")

    def test_an_empty_file_is_refused(self):
        self.refuses("", "is empty")

    def test_a_truncated_file_is_refused(self):
        self.refuses(trx(A="Passed")[:-30], "not a complete trx")

    def test_a_file_with_no_results_is_refused(self):
        self.refuses(trx(), "holds no test results")

    def test_a_name_reported_twice_is_refused(self):
        double = trx(A="Passed").replace("</Results>", '<UnitTestResult testId="A" testName="N.A.Runs" outcome="Failed" /></Results>')
        self.refuses(double, "twice")

    def test_a_good_file_is_read(self):
        self.assertEqual({"N.A.Runs": ("Passed", "boom", "N.A"), "N.B.Runs": ("Failed", "boom", "N.B")},
                         self.read(trx(A="Passed", B="Failed")))


class Compare(unittest.TestCase):
    CONTROL = {f"N.{n}.Runs": (o, None, f"N.{n}") for n, o in
               {"Kept": "Passed", "Broken": "Passed", "Gone": "Passed", "Uncompiled": "Passed", "Never": "Failed"}.items()}
    DROP_IN = {"N.Kept.Runs": ("Passed", None, "N.Kept"), "N.Broken.Runs": ("Failed", "wrong", "N.Broken")}

    def test_missing_and_uncompiled_tests_count_and_control_failures_do_not(self):
        failures = score.compare(self.CONTROL, self.DROP_IN, "Test host process crashed", {"U.cs": "CS0246"},
                                 {"N.Uncompiled": {"U.cs"}})
        self.assertEqual({"N.Broken.Runs": "wrong", "N.Gone.Runs": "never ran: Test host process crashed",
                          "N.Uncompiled.Runs": "does not compile: CS0246"},
                         {f["test"]: f["error"] for f in failures})


class Check(unittest.TestCase):
    def problems(self, passed, failures, known):
        with tempfile.TemporaryDirectory() as folder:
            score.FLOOR, score.KNOWN = pathlib.Path(folder) / "floor.json", pathlib.Path(folder) / "KNOWN-FAILURES.md"
            score.FLOOR.write_text(json.dumps({"control": {"P": 3}, "dropIn": {"P": 2}}))
            score.KNOWN.write_text(known)
            return score.check({"projects": {"P": {"control": {"passed": 3}, "dropIn": {"passed": passed, "failures": failures}}}})

    FAILED = [{"test": "N.A.Runs", "error": "wrong"}]

    def test_an_explained_failure_at_the_floor_passes(self):
        self.assertEqual([], self.problems(2, self.FAILED, "| `N.A.Runs` | differs on purpose |\n"))

    def test_below_the_floor_fails(self):
        self.assertIn("P: dropIn passes 1, the floor is 2", self.problems(1, [], ""))

    def test_a_failure_with_no_reason_fails(self):
        for known in ("", "| `N.A.Runs` | |\n", "| `N.B.Runs` | another test |\n"):
            self.assertTrue(any("no reason" in p for p in self.problems(2, self.FAILED, known)), known)

    def test_a_reason_for_a_test_that_passes_fails(self):
        self.assertEqual(["KNOWN-FAILURES.md lists N.A.Runs, which does not fail"],
                         self.problems(3, [], "| `N.A.Runs` | was broken |\n"))


if __name__ == "__main__":
    unittest.main()
