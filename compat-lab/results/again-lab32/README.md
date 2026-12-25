# The projects from AutoMapper 9 and 10, moved again with 3.0.0-lab.32

3.0.0-lab.32 changes how code written for versions below 11 is moved: the checks of one map or one profile
are in the namespace `AutoMapper.EarlierVersions`, and the command adds the using. So every project of the
three lists with a test project below version 11, and tests to compare, was moved again: 137. All of them had
been opened before. This is a check that the change made nothing worse, not a hidden result.

104 passed and 33 did not. With 3.0.0-lab.31 it was 106 and 31. 135 projects gave the same answer. The other
two passed then and failed now, so their failing tests were run 10 more times each way (`recheck.jsonl`):

| Project | Failed without the move | Failed with it |
| --- | --- | --- |
| `Hepsiburada-Backend-Bootcamp/Homework3-Sarp-Arslan`, 3 tests | 5 of 10 | 4 of 10 |
| `weijie858/abpSourceCode`, 4 tests | 10 of 10 | 10 of 10 |
| `weijie858/abpSourceCode`, 1 test | 8 of 10 | 8 of 10 |
| `weijie858/abpSourceCode`, 1 test | 4 of 10 | 5 of 10 |

They fail as often without the move, so the change is not the cause. Why the four tests of `abpSourceCode`
passed when its baseline was taken and fail every time now is not known.

`index` in `move.jsonl` is the position in the list of this run, not in the published lists.
