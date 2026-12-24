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

    def test_a_value_that_always_changes_is_not_the_one_that_was_there_before(self):
        old, case = "$.At\tSystem.DateTime 2023-02-08T00:54:24.0000000Z Utc", "0/0/existing/Plain"

        def onto(line):
            return compare.Run("\n".join(json.dumps({"id": i, "src": "same", "v": [v]}) for i, v in (("0/0/existing/Null", old), (case, line))).encode())
        self.assertEqual(compare.IDENTICAL, compare.one_case(case, onto(NOW), onto(LATER), None, onto(LAST))[0])
        self.assertEqual((compare.UNEXPLAINED, compare.VALUE), compare.one_case(case, onto(NOW), onto(LATER), None, onto(old))[:2])

    def test_a_value_the_existing_object_makes_itself_is_no_difference_where_nothing_is_mapped_onto_it(self):
        case = "0/0/existing/Null"

        def onto(*values):
            return compare.Run(json.dumps({"id": case, "src": "same", "v": list(values)}).encode())
        fourteen = onto(NAME, NOW)
        fourteen.more = [onto(NAME, LATER)]
        self.assertEqual(compare.VERSION, compare.one_case(case, onto("$\tnull"), onto("$\tnull"), fourteen, onto(NAME, LAST))[0])
        self.assertEqual(compare.OURS, compare.one_case(case, onto("$\tnull"), onto("$\tnull"), fourteen, onto(OTHER, LAST))[0])

    def test_the_example_of_a_null_source_does_not_hide_the_next_one(self):
        cases = ["0/0/existing/Null", "0/0/existing/Plain", "0/0/new/Plain"]

        def all_of(*values):
            return compare.Run("\n".join(json.dumps({"id": c, "src": "same", "v": [v]}) for c, v in zip(cases, values)).encode())
        own, ours = all_of("$\tnull", NAME, NAME), all_of(NAME, OTHER, OTHER)
        record = compare.one_map({"name": "all"}, {"name": "A -> B", "profile": "P", "from": "A"}, cases, own, own, None, ours, None)
        self.assertEqual(cases[:2], ["0/0/" + e["case"] for e in record["examples"]], record)

    def test_a_value_that_seldom_changes_is_left_out_when_more_controls_show_it(self):
        again = run(NAME)
        self.assertEqual(compare.UNEXPLAINED, verdict(run(NAME), again, None, run(OTHER))[0])
        again.more = [run(NAME), run(OTHER)]
        self.assertEqual(compare.IDENTICAL, verdict(run(NAME), again, None, run(OTHER))[0])

    def test_version_14_settles_whose_a_difference_is(self):
        self.assertEqual(compare.VERSION, verdict(run(NAME), run(NAME), run(OTHER), run(OTHER))[0])
        self.assertEqual(compare.OURS, verdict(run(NAME), run(NAME), run(NAME), run(OTHER))[0])
        self.assertEqual(compare.UNEXPLAINED, verdict(run(NAME), run(NAME), None, run(OTHER))[0])

    def test_a_value_that_changes_on_14_too_is_left_out_where_the_control_only_throws(self):
        throws, fourteen = run("throws.type\tSystem.Exception"), run(NAME, NOW)
        fourteen.more = [run(NAME, LATER)]
        self.assertEqual(compare.VERSION, verdict(throws, throws, fourteen, run(NAME, LAST))[0])
        self.assertEqual(compare.OURS, verdict(throws, throws, fourteen, run(OTHER, LAST))[0])
        self.assertEqual(compare.OURS, verdict(throws, throws, fourteen, run(NAME, NO_TIME))[0])

    def test_a_case_that_comes_back_in_neither_build_is_the_same_and_in_one_of_them_is_a_difference(self):
        def ends(how):
            return compare.Run(b"", {CASE: how})
        answers, hangs = run(NAME), ends(compare.HANGS)
        self.assertEqual(compare.IDENTICAL, verdict(hangs, hangs, None, hangs)[0])
        self.assertEqual((compare.OURS, "the drop-in does not come back"), verdict(answers, answers, answers, hangs))
        self.assertEqual(compare.VERSION, verdict(answers, answers, hangs, hangs)[0])
        self.assertEqual((compare.NOT_COMPARED, "the control does not come back"), verdict(hangs, hangs, None, answers))
        self.assertEqual(compare.NOT_COMPARED, verdict(hangs, hangs, None, ends("ends the process"))[0])

    def test_a_message_that_net_words_differently_under_14_is_not_a_difference_of_the_drop_in(self):
        def failed(message, inner):
            return run("throws.type\tE", "throws.message\t" + message, "throws.inner.message\t" + inner)
        own, fourteen = failed("old", "bad input"), failed("new", "bad input ''")
        self.assertEqual(compare.VERSION, verdict(own, own, fourteen, failed("new", "bad input"))[0])
        self.assertEqual(compare.OURS, verdict(own, own, fourteen, failed("new", "something else"))[0])
        self.assertEqual(compare.OURS, verdict(own, own, fourteen, failed("neither", "bad input"))[0])

    def test_each_path_has_to_be_as_in_the_project_or_as_in_14_which_can_run_on_another_net(self):
        # .NET 8 writes the time with a narrow space where .NET 6 has a plain one.
        six, eight = "$.Day\tSystem.String \"1:00 AM\"", "$.Day\tSystem.String \"1:00\u202fAM\""
        own, fourteen = run(NAME, six), run(OTHER, eight)
        self.assertEqual(compare.VERSION, verdict(own, own, fourteen, run(OTHER, six))[0])
        for wrong in ("$.Day\tSystem.String \"2:00 AM\"", "$.Day\tnull"):
            found = compare.one_case(CASE, own, own, fourteen, run(OTHER, wrong))
            self.assertEqual((compare.OURS, compare.VALUE, ["$.Day"]), found[:3])
        self.assertEqual(compare.OURS, verdict(own, own, fourteen, run(OTHER))[0])

    def test_a_result_that_is_partly_the_projects_and_partly_as_in_14_is_the_drop_ins_own(self):
        # Where a version changed two values, one of each is what neither of them gives.
        def two(name, number):
            return run("$.Name\t" + name, "$.Max\t" + number)
        text, other, number = 'System.String "a"', 'System.String "b"', "System.Int32 5"
        for own, fourteen in ((two("null", "null"), two(text, number)), (two(other, "null"), two(text, number)), (two(text, "null"), two("null", number))):
            left = compare.lines(own.cases[CASE])["$.Name"]
            found = compare.one_case(CASE, own, own, fourteen, two(left, number))
            self.assertEqual((compare.OURS, compare.VALUE, ["$.Name"]), found[:3])
            self.assertEqual(compare.VERSION, verdict(own, own, fourteen, fourteen)[0])

    def test_a_net_that_leaves_the_narrow_space_out_writes_the_same_time(self):
        # .NET 6 leaves out the narrow space a newer ICU puts before AM, so the text has no space at all there.
        def day(text):
            return "$.Day\tSystem.String \"%s\"" % text
        own, fourteen = run(NAME, day("1/1/0001 12:00:00AM")), run(OTHER, day("1/1/0001 12:00:00\u202fAM"))
        self.assertEqual(compare.VERSION, verdict(own, own, fourteen, run(OTHER, day("1/1/0001 12:00:00AM")))[0])
        self.assertEqual(compare.OURS, verdict(own, own, fourteen, run(OTHER, day("1/1/0001 1:00:00AM")))[0])

    def test_a_text_with_a_plain_space_is_not_the_one_without(self):
        own, fourteen = run(NAME, "$.T\tSystem.String \"a  b\""), run(OTHER, "$.T\tSystem.String \"a b\"")
        self.assertEqual(compare.OURS, verdict(own, own, fourteen, run(OTHER, "$.T\tSystem.String \"a  b\""))[0])

    def test_nothing_is_as_in_the_project_by_path_when_only_one_of_the_two_throws(self):
        throws, both = run("throws.type\tSystem.Exception"), run(NAME, NOW)
        found = compare.one_case(CASE, throws, throws, both, run(NAME))
        self.assertEqual((compare.OURS, compare.THROWS, ["$.At"]), found[:3])
        found = compare.one_case(CASE, both, both, both, throws)
        self.assertEqual((compare.OURS, compare.THROWS, ["throws.type", "throws.message"]), found[:3])

    def test_what_is_shown_of_a_difference_is_where_14_differs_too(self):
        def three(first, second, third):
            return run("$.A\t" + first, "$.B\t" + second, "$.C\t" + third)
        own, fourteen, ours = three("1", "1", "1"), three("2", "1", "1"), three("2", "1", "3")
        plan = {"configurations": [{"name": "c", "kind": "in code", "skipped": "", "maps": [{"name": "m", "profile": "", "from": "A", "to": "B"}]}]}
        shown = compare.project(plan, own, own, fourteen, ours)[1][0]["examples"][0]
        self.assertEqual(({"$.C": "1"}, {"$.C": "1"}, {"$.C": "3"}), (shown["own"], shown["14"], shown["dropIn"]))

    def test_what_differs_from_the_project_is_shown_before_what_only_differs_from_14(self):
        # A 14 that cannot build a configuration lacks every line of it, which hid the one line that mattered.
        def built(message):
            return run(*("$.%s\tmap" % name for name in "ABCDEFG"), "$.Z\t" + message)
        found = compare.one_case(CASE, built("1"), built("1"), run("$.Y\t0"), built("2"))
        self.assertEqual((compare.OURS, "$.Z", 9), (found[0], found[2][0], len(found[2])))

    def test_a_configuration_the_swapped_in_14_cannot_load_has_no_14_to_compare_with(self):
        def built(*lines):
            return compare.Run(json.dumps({"id": "0/build", "v": list(lines)}).encode())
        own, ours = built("map A -> B\tP", "invalid\told words"), built("map A -> B\tP", "invalid\tnew words")
        missing = built("throws.type\tSystem.MissingMethodException", "throws.message\tMethod not found")
        for fourteen, expected in ((missing, compare.UNEXPLAINED), (built("throws.type\tSystem.ArgumentException"), compare.OURS), (ours, compare.VERSION)):
            found = compare.one_configuration(0, own, own, fourteen, ours)
            self.assertEqual(expected, found["verdict"])
        found = compare.one_configuration(0, own, own, missing, ours)
        self.assertEqual({"invalid": "new words"}, found["example"]["dropIn"])
        self.assertEqual(compare.IDENTICAL, compare.one_configuration(0, missing, missing, missing, missing)["verdict"])
        self.assertEqual(compare.OURS, compare.one_configuration(0, missing, missing, missing, ours)["verdict"])

    def test_a_project_without_a_moved_build_counts_the_maps_a_comparison_would_have(self):
        pair = {"name": "A -> B", "profile": "P", "from": "A", "to": "B"}
        first = {"name": "all profiles", "kind": "all profiles", "skipped": "", "maps": [pair, pair]}
        plan = {"configurations": [first, {**first, "skipped": "the same profiles and settings as an earlier one"}]}
        nothing = compare.Run(b"")
        self.assertEqual((2, 2), (compare.maps_in(plan), len(compare.project(plan, nothing, nothing, None, nothing)[1])))

    def test_a_map_no_run_reached_is_not_compared_though_its_configuration_differs(self):
        maps = [{"name": n, "profile": "P", "from": "A", "to": "B"} for n in ("reached", "not reached")]
        plan = {"configurations": [{"name": "c", "kind": "in code", "skipped": "", "maps": maps}]}

        def built(text, *cases):
            return compare.Run("\n".join(json.dumps({"id": i, "src": "same", "v": [v]}) for i, v in (("0/build", text), *cases)).encode())
        found = compare.project(plan, built(NAME, (CASE, NAME)), built(NAME, (CASE, NAME)), built(OTHER, (CASE, NAME)), built(OTHER, (CASE, NAME)))[1]
        self.assertEqual([compare.IDENTICAL, compare.NOT_COMPARED], [m["verdict"] for m in found])
        found = compare.project(plan, built(NAME, (CASE, NAME)), built(NAME, (CASE, NAME)), built(OTHER), built(OTHER))[1]
        self.assertEqual([compare.VERSION] * 2, [m["verdict"] for m in found])


if __name__ == "__main__":
    unittest.main(verbosity=2)
