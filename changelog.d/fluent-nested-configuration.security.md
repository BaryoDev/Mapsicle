- `Mapsicle.Fluent`: the configuration for a pair was skipped whenever that pair was reached as a
  member of another mapped type. `ForMember(d => d.Password, o => o.Ignore())` on the `User` to
  `UserDto` pair kept the password out of `Map<UserDto>(user)` and copied it into
  `Map<OrderDto>(order).Customer` and into every element of `order.Watchers`. Anyone relying on
  `Ignore`, `Condition`, `ResolveUsing`, `MapFrom`, `ConstructUsing`, `BeforeMap`, `AfterMap`,
  `Include`, `ReverseMap` or `CreateConverter` for a type that also appears inside another mapped
  type was affected, through `Map`, `Map(source, destination)` and the mapper registered by
  `AddMapsicle`. A nested member, an element of a list, array, set or collection interface, a
  dictionary value and a collection with no setter now map through the configured pair at any
  depth, including under a parent pair that has no `CreateMap`. A member declared as a base type
  maps as the instance it holds, as `Map<TDest>(object)` does at the top level.
- `Mapsicle.Fluent`: the same configuration was also skipped in three places at the top level.
  `Map<TSource, TDest>(source)` looked for a pair for `TSource`, so a `User` passed as its base
  class, as an interface or as `object` was mapped by convention, and so was everything called
  through it (`MapTo<TSource, TDest>(mapper)` in `Mapsicle.Dapper`, `CachedMapper.Map<TSource,
  TDest>` and `MapWithConvention<TSource, TDest>`). `Map(source, destination)` looked for the
  exact pair only, so a derived instance skipped the pair registered for its base type. A
  converter to a nullable value type, such as `CreateConverter<decimal, decimal?>`, was not
  applied to a member of a nested pair. All three now follow the instance, as `Map<TDest>(object)`
  does.
- `Mapsicle.Fluent`: a pair whose destination is a struct or a record struct came back with every
  member at its default once the pair had a `CreateMap`, from `Map` and as a nested member or
  element. It is now mapped, and its configuration applies, at the top level and as a member, a
  list or array element and a dictionary value.
- Behaviour changes that come with these fixes. To tell whether an application is affected, look
  for a `CreateMap<A, B>` or a `CreateConverter<A, B>` where `B` is also the type of a member, a
  collection element or a dictionary value of another destination type.
  - Such a member used to be mapped by convention and now follows the configuration. A `MapFrom`
    that was silently skipped there now runs, and `BeforeMap` and `AfterMap` now fire once per
    nested instance.
  - `Map<TSource, TDest>(source)` and `Map(source, destination)` use the pair for the type of the
    instance, not for `TSource`. A member only the instance's type has is now mapped when the
    destination has a member for it. With `Include`, `Map<Animal, AnimalDto>(dog)` now returns the
    `DogDto` that `Map<AnimalDto>(dog)` already returned.
  - A member whose type is the same on both sides is still handed over by reference, unless a pair
    in the configuration applies to the instance it holds, such as a map from that type to itself.
    Then the member is mapped through the pair and the destination gets its own instance. Within
    one `Map` call each source instance is copied once: members that held the same object hold the
    same copy, and a child that points back at its parent points at the copy of the parent.
  - A member that is a struct of another type than its source used to stay at its default. It is
    now mapped when a pair in the configuration applies to it, and stays at its default otherwise.
  - A `Condition` on a member that is itself a configured pair is asked before the member is
    mapped. When it is false the nested pair is not mapped and its hooks do not run, on `Map` and
    on `Map(source, destination)` alike.
  - How deep a chain with no cycle maps before the stack guard stops it has moved, because a
    nested pair now runs through the fluent mapper's frames. On a 1 MB stack on .NET 8 a chain
    through a member stops at 2,069 levels (1,566 on a first call and 6,438 on a warm one before),
    through a list at 585 (33 before), through a dictionary value at 580 (816 before) and through a
    collection with no setter at 783 (1,656 before). Nothing overflows the stack.
- Cost of these fixes, measured on .NET 8 on arm64. A pair with no member that can reach a
  configured pair allocates what it did, and so does a configured pair with a nested configured
  member (88 B), a nested list of five (440 B) and the typed entry point (56 B). Three things cost
  more. A destination that cannot be constructed empty and then filled, such as a positional
  record, is built whole by the core mapper and its nested configured members are then mapped a
  second time through the configuration: an order with ten lines, a product and an owner, all
  records, went from 1,432 B to 4,264 B a call, and a chain of records 1,000 deep from 141 KB to
  15.7 MB. With a converter to a type as common as `string` registered, the nested members of a
  pair the converter does not apply to are still checked for it on every call: a parent with one
  nested member and a list of three allocates the same 248 B and took about 410 ns where it took
  130 to 210 ns. A `Map` call that copies more than one instance through a map from a type to
  itself allocates one dictionary for the call, 224 B at four copies.
- Still mapped by convention, with the element or member pair's configuration skipped: the elements
  of any destination collection other than `List<T>`, an array, `HashSet<T>`, a collection
  interface or `Dictionary<,>` (`Queue<T>`, `Stack<T>`, `LinkedList<T>`, `ObservableCollection<T>`,
  `SortedSet<T>`, `ConcurrentBag<T>` and `ConcurrentQueue<T>` among them), at the top level and
  nested alike. A member that reaches its destination only through a constructor parameter with no
  setter. The elements of a collection whose type is the same on both sides, when the only pair
  for them is registered from a derived type or an interface and not from the declared element
  type.
