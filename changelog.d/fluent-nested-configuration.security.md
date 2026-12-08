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
- Behaviour change that comes with that fix: an application with a `CreateMap` for a pair that also
  appears as a member of another mapped type gets different output for that member, because it used
  to be mapped by convention and now follows the configuration. A `MapFrom` that was silently
  skipped there now runs, and `BeforeMap` and `AfterMap` now fire once per nested instance. To tell
  whether an application is affected, look for a `CreateMap<A, B>` where `B` is also the type of a
  member, a collection element or a dictionary value of another destination type. A member whose
  type is the same on both sides is still handed over by reference, unless the configuration has a
  map from that type to itself, in which case the member is now mapped through it and the
  destination gets its own instance.
- Still mapped by convention, with the element or member pair's configuration skipped: the elements
  of a destination collection the fluent mapper does not fill itself (`Queue<T>`, `Stack<T>`,
  `ObservableCollection<T>`, `SortedSet<T>`, custom collection classes), at the top level and
  nested alike, and a member that reaches its destination only through a constructor parameter with
  no setter.
