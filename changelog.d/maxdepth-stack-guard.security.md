- **A raised `MaxDepth` no longer lets a deep graph crash the process.** The stack was checked only
  past `MaxDepth`, so a chain long enough to overflow the stack below that depth killed the process.
  On a 1 MB thread a `MaxDepth` of 1,000 was enough. Every level from 32 on is now checked in the
  static, factory and fluent mappers, and mapping stops there as it already did past `MaxDepth`.
  With the default of 32 nothing changes. With `MaxDepth` raised to 1,000, a chain of 200 took 3 to
  12 percent longer in the static mapper.
