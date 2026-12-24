# The opened sealed projects, moved again with 3.0.0-lab.31

These projects were opened by the final run of `e540896`, so the builders have seen them. This is a check
that the next version made nothing worse. It is not a hidden result and does not change the one beside it.

343 of the 344 were moved. 315 passed and 28 did not. `radigurev/warehouse` has no result: one of its test
projects takes about as long as the lab's limit of 600 seconds, and twice it was stopped before anything was
moved. With `e540896` it passed. Its 238 maps give the same results side by side with 3.0.0-lab.31.

One answer differs from the final run. `ratnikovv28/NutriFitLogBackendApp` has a test with a random number
in its name. The same number came up in both runs before the move, so the lab took it for a fixed name and
then missed it afterwards. It is counted as a failure.
