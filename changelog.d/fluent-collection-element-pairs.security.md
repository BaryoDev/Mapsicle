- `Mapsicle.Fluent`: a list, array, set or dictionary member whose type is the same on both sides
  was handed over whole unless every element was certain to have a pair. With
  `CreateMap<Admin, User>().ForMember(d => d.Password, o => o.Ignore())`, an `Admin` held in a
  `List<User>` came back as the same `Admin` with its password, while the same `Admin` in a member
  declared `User` was mapped and the password left out. The collection is now rebuilt when a pair
  for a derived type or an interface of the element can apply: each element a pair applies to is
  mapped through it, and every other element is the same instance it was. Such a member is a new
  collection instead of the source's own.
- `Mapsicle.Fluent`: a dictionary key was handed over as it was whenever it already had the key
  type, so a pair that applied to it never ran. An `Admin` used as a key kept the password its
  pair ignores, in a member and at the top level, and a dictionary whose only configured type was
  its key was not rebuilt at all. Keys now go through the pair or converter that applies to them,
  and are kept as they are only when none does. When two source keys map to one destination key,
  `Map` throws `InvalidOperationException` instead of letting the second entry replace the first.
