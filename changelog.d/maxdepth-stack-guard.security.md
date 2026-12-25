- **A raised `MaxDepth` no longer lets a deep graph crash the process.** The stack was checked only
  past `MaxDepth`, so a chain long enough to overflow the stack below that depth killed the process.
  On a 1 MB thread a `MaxDepth` of 1,000 was enough. Every level from 32 on is now checked in the
  static, factory and fluent mappers, and mapping stops there as it already did past `MaxDepth`.
  At the default of 32 those chains did not crash. With `MaxDepth` raised to 1,000, a chain of 200
  took 3 to 12 percent longer in the static mapper.
  A map now stops with some stack to spare, so with a raised `MaxDepth` it can stop earlier than it
  used to: 1,115 levels instead of 1,258 in one 1 MB test.
- **A struct that holds a list of itself is depth checked.** It was not counted at any level in the
  static mapper, or in the fluent mapper for a pair with no `CreateMap`, so a deep one crashed the
  process even with the default `MaxDepth`.
  A struct that computes a collection of its own type (`IEnumerable<Range> Split`) is counted too,
  since the two look the same to reflection. Its result is unchanged, but a list of 1,000 took 158
  microseconds instead of 16. With `PreserveReferences` on, a list of either kind of struct held by
  two members now comes back as one list.
