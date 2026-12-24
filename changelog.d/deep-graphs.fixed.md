- A graph with no cycle in it now comes back whole or the call throws. It could come back cut short with
  nothing said unless `Mapper.Logger` was set: where the thread's stack was nearly used up, or past
  10,000 levels, everything below was left null, so a 30,000 element chain mapped on a 1 MB thread held
  1,233 elements. The call now throws an `InvalidOperationException` that gives the depth and says what
  to do, on the static, typed, list, dictionary and existing-destination entry points, a `MapperFactory`
  mapper, `Mapsicle.Fluent` and every package built on them, and the thread maps as usual afterwards.
  A destination passed in may be partly filled when it throws. The 10,000 level limit is gone, so a
  chain of 30,000 maps whole on a thread with room for it. Cycles are unchanged: a reference back to an
  instance still being mapped is left null.
- Past `MaxDepth`, the items of a list, array or other collection came back as nulls when their type
  holds other objects but cannot hold its own type. In a chain 200 levels deep whose nodes each held a
  `List<Order>` of orders with an address, 169 of the 200 lists lost items. So did an instance that a
  getter or a resolver maps into a second type past `MaxDepth`. Both are mapped.
- Raising `Mapper.MaxDepth` or `MapperOptions.MaxDepth` no longer moves the stack check down with it. With
  `MaxDepth` at a million, a 30,000 element chain overflowed the stack, which ends the process. So did a
  fluent `CreateConverter` or `ConstructUsing` that maps its own members down such a chain. All throw.
- The static mapper maps deeper graphs in a process that has just started. The runtime starts each
  method on unoptimized code with frames about three times the size, so the first request after a
  start had room for a third of the depth of a later one. A new process on .NET 10 with a 1 MB stack
  mapped a chain 1,050 levels deep and a tree of lists 385, and now maps 3,520 and 830. A warm tree
  of lists takes about a tenth longer on .NET 8, and no longer on .NET 10.
- The message for a graph too deep for the stack also names the other cause: a converter or resolver
  that asks for the map it is part of. It never ends, and the advice to use a larger stack is no help there.
- The error for a graph too deep for the stack, and the one for `MaxObjectsPerCall` reached far down,
  come out quickly on .NET 6 and 8. The time grew with the square of the depth, because the runtime
  records every compiled map one throw goes past: on .NET 8 a chain too deep for an 8 MB stack took 17
  seconds to throw through `MapTo`, 11 through `MapperFactory` and 3 through `Mapsicle.Fluent`, and now
  takes under half a second through each. It is the same exception object with the same message, thrown
  afresh every 251 levels on its way out, so its stack trace starts at the last of those throws and a
  debugger or a first-chance handler sees it several times. An exception from your own code is untouched.
