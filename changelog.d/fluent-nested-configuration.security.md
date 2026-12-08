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
  goes through the pair for the instance it holds, as `Map<TDest>(object)` does at the top level.
- `Mapsicle.Fluent`: the same configuration was also skipped in three places at the top level.
  `Map<TSource, TDest>(source)` looked for a pair for `TSource`, so a `User` passed as its base
  class, as an interface or as `object`, and a struct passed as its nullable, was mapped by
  convention, and so was everything called through it (`MapTo<TSource, TDest>(mapper)` in
  `Mapsicle.Dapper`, `CachedMapper.Map<TSource, TDest>` and `MapWithConvention<TSource, TDest>`).
  `Map(source, destination)` looked for the exact pair for `TSource` and `TDest` only, so a
  derived instance skipped the pair registered for its base type, and a destination object of a
  derived type skipped the pair registered for that type. A converter to a nullable value type,
  such as `CreateConverter<decimal, decimal?>`, was not applied to a member of a nested pair. All
  three now follow the instance, as `Map<TDest>(object)` does, and `Map(source, destination)`
  follows the destination object as well.
- `Mapsicle.Fluent`: when an instance had no pair registered for its own type,
  `Map<TDest>(object)` used the first registered pair the instance could be cast to. With
  `CreateMap<Person, View>()` registered before `CreateMap<User, View>().ForMember(d => d.Password,
  o => o.Ignore())`, an `Admin` that derives from `User` went through the `Person` pair and the
  `Ignore` was skipped, and swapping the two lines changed the result. Anyone with two pairs onto
  one destination type, from two types of one inheritance chain or from a class and an interface
  it implements, was affected for instances of a type further down with no pair of its own. The
  order of registration is no longer looked at. On every entry point and for a nested member the
  pair that applies is the one for the instance's own type, and otherwise the nearest above it: a
  base class is as far as the steps up to it, an interface is as far as the class that brought it
  in, and of two interfaces at one distance the one that extends the other applies. When a pair
  for a class and a pair for an interface are equally near, the one registered for the type the
  caller named applies (`TSource`, or the declared type of the member, the collection's elements
  or the dictionary's values). When that does not settle it the map throws an
  `InvalidOperationException` naming the pairs, the first time such an instance is mapped. A pair
  reached through `Include` applies after a pair registered for the destination type asked for.
- `Mapsicle.Fluent`: a pair whose destination is a struct or a record struct came back with every
  member at its default once the pair had a `CreateMap`, from `Map` and as a nested member or
  element. It is now mapped, and its configuration applies, at the top level and as a member, a
  list or array element and a dictionary value. A `BeforeMap` or `AfterMap` on such a pair still
  runs on a copy of the struct, so it cannot change the result.
- Behaviour changes that come with these fixes. To tell whether an application is affected, look
  for a `CreateMap<A, B>` or a `CreateConverter<A, B>` where `B` is also the type of a member, a
  collection element or a dictionary value of another destination type.
  - Such a member used to be mapped by convention and now follows the configuration. A `MapFrom`
    that was silently skipped there now runs, and `BeforeMap` and `AfterMap` now fire once per
    nested instance.
  - `Map<TSource, TDest>(source)` and `Map(source, destination)` choose the pair for the type of
    the instance, not for `TSource`, and `Map(source, destination)` for the type of the destination
    object, not for `TDest`. The members it writes are still those of `TDest`, or of the pair's
    destination type when the pair is registered for a type below `TDest`. With `Include`,
    `Map<Animal, AnimalDto>(dog)` now returns the `DogDto` that `Map<AnimalDto>(dog)` already
    returned.
  - Two pairs that fit an instance equally, with no pair for the instance's own type and no named
    type to choose by, now throw where the first registered one was used.
  - A pair registered for a base class or an interface reads the members of that type and no
    others, on every entry point. `Map<TDest>(object)` used to read the instance's own members
    through such a pair, so `CreateMap<Person, View>()` applied to a `User` copied
    `User.Password` into a `View` with a `Password`. It no longer does, and a member only the
    derived type has is no longer copied through a base pair. A pair on an interface now reads
    members the instance implements explicitly, and does not read members the interface inherits
    from another interface. Configured pairs nested under the members that are read still apply.
  - With no pair that fits the instance, `Map(source, destination)` maps by convention from the
    instance's own type, as `Map<TSource, TDest>(source)` and `Map<TDest>(object)` already did. It
    read the members of `TSource` before, so a member only the instance's type has is now copied
    there when the destination has a member for it.
  - A member whose type is the same on both sides is still handed over by reference, unless a pair
    in the configuration applies to the instance it holds, such as a map from that type to itself.
    Then the member is mapped through the pair and the destination gets its own instance. Within
    one `Map` call each source instance is copied once: members that held the same object hold the
    same copy, and a child that points back at its parent points at the copy of the parent.
  - A member that is a struct of another type than its source used to be left alone. It is now
    mapped when a pair in the configuration applies to what the source member holds, and is left
    as it was otherwise. A cycle through such a pair stops at the depth limit with a struct at its
    default, where a class member would be null.
  - A `Condition` on a member that is itself a configured pair is asked before the member is
    mapped. When it is false the nested pair is not mapped and its hooks do not run, on `Map` and
    on `Map(source, destination)` alike.
  - How deep a chain with no cycle maps before the stack guard stops it has moved, because a
    nested pair now runs through the fluent mapper's frames. On a 1 MB stack on .NET 8 a chain
    through a member stops at 2,633 levels (1,566 on a first call and 6,438 on a warm one before),
    through a list at 604 (33 before), through a dictionary value at 610 (816 before) and through a
    collection with no setter at 805 (1,656 before). Nothing overflows the stack.
- Cost of these fixes, measured on .NET 8 on arm64. A pair with no member that can reach a
  configured pair allocates what it did, and so does a configured pair with a nested configured
  member (88 B), a nested list of five (440 B) and the typed entry point (56 B). A nested
  configured pair takes longer for the same bytes, about 1.4 to 2 times: one nested member took
  78 ns where it took 55 ns, 65 ns against 37 ns onto an existing destination, a nested list of
  five 242 ns against 143 ns and a nested list of 1,000 took 23.9 microseconds against 12.3. Four
  things allocate more. A struct element that goes through a pair is boxed once: a list of 100
  struct elements allocates 4,880 B where it allocated 1,680 B for elements that came back empty.
  A destination that cannot be constructed empty and then filled, such as a positional
  record, is built whole by the core mapper and its nested configured members are then mapped a
  second time through the configuration: an order with ten lines, a product and an owner, all
  records, went from 1,432 B to 4,264 B a call, and a chain of records 1,000 deep from 141 KB to
  15.7 MB. With a converter to a type as common as `string` registered, the nested members of a
  pair the converter does not apply to are still checked for it on every call: a parent with one
  nested member and a list of three allocates the same 248 B and took about 250 ns where it took
  about 120 ns. A `Map` call that copies more than one instance through a map from a type to
  itself allocates one dictionary for the call, 248 B at four copies.
- Not mapped at all: a destination declared as a nullable struct stays null even when a pair onto
  the struct is configured (a `UserDto?` member, a `List<UserDto?>` and `Map<UserDto?>(user)`,
  where `UserDto` is a struct). Nothing is copied into it.
- Still mapped by convention, with the element or member pair's configuration skipped: the elements
  of any destination collection other than `List<T>`, an array, `HashSet<T>`, a collection
  interface or `Dictionary<,>` (`Queue<T>`, `Stack<T>`, `LinkedList<T>`, `ObservableCollection<T>`,
  `SortedSet<T>`, `ConcurrentBag<T>` and `ConcurrentQueue<T>` among them), at the top level and
  nested alike. A member that reaches its destination only through a constructor parameter with no
  setter. The elements of a collection whose type is the same on both sides, when the only pair
  for them is registered from a derived type or an interface and not from the declared element
  type.
