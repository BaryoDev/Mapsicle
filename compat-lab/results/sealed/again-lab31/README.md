# The opened sealed projects, moved again with 3.0.0-lab.31

These projects were opened by the final run of `e540896`, so the builders have seen them. This is a check
that the next version made nothing worse. It is not a hidden result and does not change the one beside it.

343 of the 344 were moved. `radigurev/warehouse` is missing: it did not finish in time before the
drop-in was involved, and is being tried again. 315 passed and 28 did not.

One answer differs from the final run. `ratnikovv28/NutriFitLogBackendApp` has a test with a random number
in its name. The same number came up in both runs before the move, so the lab took it for a fixed name and
then missed it afterwards. It is counted as a failure.
