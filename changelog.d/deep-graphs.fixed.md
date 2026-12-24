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
