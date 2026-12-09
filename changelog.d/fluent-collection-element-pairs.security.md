- `Mapsicle.Fluent`: a list, array, set or dictionary member whose type is the same on both sides
  was handed over whole unless every element was certain to have a pair. With
  `CreateMap<Admin, User>().ForMember(d => d.Password, o => o.Ignore())`, an `Admin` held in a
  `List<User>` came back as the same `Admin` with its password, while the same `Admin` in a member
  declared `User` was mapped and the password left out. The collection is now rebuilt when a pair
  for a derived type or an interface of the element can apply: each element a pair applies to is
  mapped through it, and every other element is the same instance it was. Such a member is a new
  collection instead of the source's own.
