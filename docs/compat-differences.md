# How Mapsicle.Compat differs from AutoMapper

`Mapsicle.Compat` runs code written against AutoMapper 9 to 14. It follows version 14.0.0. This page
lists where it does not, and what changes for code that comes from an earlier version.

It is an independent project, not affiliated with AutoMapper. What it adapted from AutoMapper 14.0.0
is listed in `THIRD-PARTY-NOTICES.md`.

## Different from 14 on purpose

| What | AutoMapper 14.0.0 | Mapsicle.Compat |
| :--- | :---------------- | :-------------- |
| A graph too deep for the thread's stack | The process ends. Nothing can catch it. | `MappingTooDeepException`, an `AutoMapperMappingException`, before the stack runs out. No result is returned. A destination you passed in may be partly filled. |
| How deep a graph can be | Until the stack overflows. | Somewhat less, because part of the stack is kept free to stop safely. See below. |
| A cycle only a resolver, converter or constructor function follows | The process ends. | The same exception. |
| `RecursiveQueriesMaxDepth` too high for the stack in ProjectTo | The process ends. | The same exception. |
| An error a long way down | Wrapped once for every level. | The innermost 32 levels are wrapped and the rest pass it on, because wrapping at every level can itself exhaust the stack. |
| The printed stack of an error in a deep graph | Every frame. | The first and last 20 when there are more than 200. |
| `[IgnoreMap]` | Does not exist. | Ignores the member, as version 10 did: it wins over `ForMember`, and guards the member of that name in the `ReverseMap` too. |
| `[MapTo]` | Does not exist. | Names the destination member, as versions 9 and 10 did. |
| `System.ComponentModel.TypeConverter` | Not used. | Used last, where 14 would report a missing map. Such a pair no longer fails validation. Blank text for a value type, such as `DateOnly`, throws a `FormatException` inside the mapping exception, as it does for a `DateTime` in 14. The converters of .NET would give 0001-01-01. |
| Members removed between 9 and 14 | Do not compile. | The common ones are there. See below. |
| Assembly name | `AutoMapper` | `Mapsicle.Compat`. A package compiled against `AutoMapper.dll` cannot use it. |

### How deep

The deepest graph that maps, measured on .NET 10 on Linux over 17 ways a map can recurse. A search
narrowed each figure to within 3 percent, and the size of the objects moves it.

| Stack | AutoMapper 14.0.0, then the process ends | Mapsicle.Compat, then an exception |
| :---- | :--------------------------------------- | :--------------------------------- |
| 256 KB | 450 to 838 levels | 275 to 560 levels |
| 1 MB | 1,937 to 3,402 levels | 1,996 to 3,988 levels |
| 8 MB | 15,705 to 27,189 levels | 18,283 to 36,563 levels |

On 1 MB, the usual size on Windows, a plain chain of objects maps 3,988 levels deep instead of 3,226.
One of the 17 ways, a list of children, goes less deep there: 2,347 levels instead of 2,464. On 256 KB
all of them do, because part of the stack is kept free to be able to refuse. A graph between two such
figures maps under 14 and raises the exception here. A larger stack maps it:
`new Thread(work, maxStackSize)`.
`python3 compat-lab/advisories.py --deepest` measures all of this again.

## Packages made for AutoMapper

A package compiled against `AutoMapper.dll` cannot use the drop-in, so the drop-in contains the common
ones itself, with the same namespaces, types and methods. Take out the reference to the package and
keep the code. Each follows the last release made for AutoMapper 14 and passes that release's own tests.

| Package | Follows | Its own tests |
| :------ | :------ | :------------ |
| `AutoMapper.Extensions.ExpressionMapping` | 8.0.0 | 361 of 361 |
| `AutoMapper.Extensions.EnumMapping` | 4.1.0 | 73 of 73 |
| `AutoMapper.Collection` | 11.0.0 | 27 of 27 |

`AutoMapper.Contrib.Autofac.DependencyInjection` and `AutoMapper.Collection.EntityFrameworkCore` are not in
it, because they need Autofac and Entity Framework Core.
[The migration guide](migrating-from-automapper.md#two-packages-to-replace-by-hand) has the lines that
replace them.

Two things from earlier releases are not in it, because the packages took them out themselves:
`UseAsDataSource()` without a mapper, from ExpressionMapping 2 and earlier, and `IConfigurationObjectMapper`,
from AutoMapper.Collection 7 and earlier. Code that uses one does not build after the move. Unless you passed
`--no-verify`, `mapsicle-migrate` says so and exits with 1.

Different on purpose:

- Expression mapping: an expression too deep for the thread's stack, such as a filter with thousands of
  conditions, raises `MappingTooDeepException`.
- `AddCollectionMappers`: a custom `IObjectMapper` works only in the configuration it was added to. In
  AutoMapper.Collection the first configuration to map a pair of collection types decides for all.

## Coming from 9 to 13

Where an earlier version behaved differently, 14 wins. These are the changes AutoMapper made on the
way, from its own upgrade guides and from running the same code on 9.0.0, 10.1.1, 11.0.1, 12.0.0,
12.0.1, 13.0.1 and 14.0.0:

| Since | What changes |
| :---- | :----------- |
| 10 | A collection without a setter is filled. Ignore it to keep the old behaviour. |
| 10 | An optional constructor parameter is filled when the source has a match. |
| 10 | `UseDestinationValue` is inherited. |
| 10 | `AllowNull` applies to `Map`, not only to ProjectTo. |
| 10 | At `MaxDepth`, a collection is empty or null. It used to hold nulls. |
| 10 | `ReverseMap` also reverses `MapFrom` given as text, and the naming conventions. |
| 10 | Source validation counts only simple members in `MapFrom`. |
| 10 | `ProjectTo` maps an enum to another enum. It used to throw. |
| 11 | When `MapFrom` is one chain of members and calls, a null met inside a call throws, such as a null line in `MapFrom(s => s.Lines.Max(l => l.Price))`. It used to give the default value. A null before a dot, such as `s.Lines` here, still does. |
| 11 | A call on a null nullable at the end of `MapFrom` gives null or the default of the type. So `MapFrom(s => s.Active.GetValueOrDefault(true))` gives false for a null, where it gave true. `MapFrom(s => s.Active ?? true)` gives true in every version. `mapsicle-migrate` points at each such `GetValueOrDefault`. |
| 11 | A read only collection already on the destination, such as `IEnumerable<T>`, is replaced through its setter. It used to be filled. |
| 11 | A member whose type has a constructor with one parameter of the source type, such as `new Email(string)`, is built with it, without a map. It used to throw, and `AssertConfigurationIsValid()` reported it. |
| 11 | Mapping onto an existing object that holds an array: where the member is declared as `ICollection<T>` or `IList<T>` and the source has a list, the call throws, because an array cannot be filled. The array used to be replaced. A member declared as an array is still replaced. |
| 11 | An array member without a setter, on an existing object, has its elements set to null when the source list is null. It used to be left alone. |
| 11 | A list with a `Condition` that is false, on an existing object, is left alone when the source list is null too. It used to be emptied. |
| 11 | `AddTransform` on a map also changes what goes to a constructor. |
| 11 | A string is no longer mapped to an array letter by letter, only to a list such as `List<char>`. A `string` to `char[]` throws, and `AssertConfigurationIsValid()` reports it. `cfg.CreateMap<string, char[]>().ConvertUsing(s => s == null ? new char[0] : s.ToCharArray())` brings it back. |
| 11 | `ProjectTo` converts what it passes to a constructor, such as an enum to a string or a list of mapped items. It used to throw. |
| 11 | `ProjectTo` maps a list to a string as the name of the list's type, as `Map` does. It used to throw, which showed the mistake. |
| 11 | An interface destination needs `AsProxy()`. |
| 11 | A dictionary whose key and value types stay the same, such as `Dictionary<string, List<Line>>`, is a new dictionary with the values of the source in it. Before, a value that is a list was copied, and one with a map of its own was mapped. A change to such a value now shows on both sides. |
| 11 | Prefixes and postfixes set globally apply in every profile. |
| 11 | An indexer counts as a property named `Item`. |
| 12 | When a map or a member is set up twice, the last one counts. For a member set with both a resolver and an expression, the resolver used to win, whichever came last. |
| 12 | Naming conventions split names in a simpler way. |
| 12 | `Map(null, existing)` returns `existing`, unchanged. It used to return null, so code that checks the result for null stops noticing a null source. |
| 12 | A null list mapped with a map of its own, such as `CreateMap<List<A>, IEnumerable<B>>()`, gives an empty list. In 11 it gave null. |
| 12 | A null on the way to a flattened member, such as `Customer` for `CustomerName`, gives null or zero. The member used to be left alone, so a default set by the class, or the value of an existing destination, stayed. In 11 that also went for a path in `MapFrom`. |
| 12 | A null source value clears a simple member set with `UseDestinationValue()`. The value of the destination used to stay. |
| 12 | `ProjectTo` passes the constructor the source member with the same name, as `Map` does. `ForMember` for that member used to be used there, and now does nothing. `ForCtorParam` sets it for both. |
| 12 | `ReverseMap` no longer writes back a flattened member that the first map ignores. With `ForMember(d => d.CustomerName, o => o.Ignore())`, `Customer.Name` used to be filled on the way back and now is not. `.ReverseMap().ForPath(s => s.Customer.Name, o => o.MapFrom(d => d.CustomerName))` brings it back. |
| 12 | `AddGlobalIgnore("Customer")` no longer keeps `ReverseMap` from filling `Customer` out of flattened members such as `CustomerName`. If the ignore protects it, add `.ReverseMap().ForMember(s => s.Customer, o => o.Ignore())`, which works in every version. |
| 12 | `context.Options` was removed. The drop-in keeps it, but `context.Options.Items` throws `InvalidOperationException` in a call to `Map` without options, as `context.Items` does. It used to be empty there. `context.TryGetItems(out var items)` works in both kinds of call. `mapsicle-migrate` points at each such line. |
| 12 | `ProjectTo` over a map with a type converter, given as a class or an object, fills no members. It used to fill them as if the converter were not there. `ConvertUsing(s => new B { ... })` is used by both. |
| 12 | For code that reads the configuration itself: `PropertyMap.SourceMember` is null when `MapFrom` takes a longer path, such as `s => s.Customer.Name`. It used to be the member of the source with the same name, if there is one. What a map gives is not affected. |
| 12.0.1 | A null nested object clears the one on an existing destination, as before 12. Only 12.0.0 kept it. |
| 13 | `ProjectTo` uses the map of a derived type when the base map includes one, as `Map` always did. It used the base map for every item, so members only the derived map fills were left out. A provider now gets a type test in the query. |
| 13 | Source objects are compared by reference, not with `Equals`, when references are preserved. |
| 14 | When `AssertConfigurationIsValid()` finds both unmapped members and types it cannot map, it throws an `AggregateException` that holds each `AutoMapperConfigurationException`. It used to throw only the one about the unmapped members. |

Members of earlier versions that work without a source change: `ForAllMaps`, `ForAllPropertyMaps`,
`Advanced` and `Mappers` without `Internal()`, `ForAllOtherMembers`, `AllowAdditiveTypeMapCreation`,
`ResolutionContext.Options` with `CreateInstance<T>()`, `GetAllTypeMaps`, `FindTypeMapFor` and
`ResolveTypeMap` on `IConfigurationProvider`, and `IMapper.ServiceCtor` (on .NET 8 and later).

The checks of one map or one profile, such as `AssertConfigurationIsValid<TProfile>()` on
`IConfigurationProvider`, need `using AutoMapper.EarlierVersions;`. `mapsicle-migrate` adds it. Since version 11
they are behind `Internal()`, which works too.

Not provided, so the code has to change:

- Types 14 moved are only where 14 has them: `TypePair` in `AutoMapper.Internal`, `IObjectMapper` and
  `ObjectMapper<,>` in `AutoMapper.Internal.Mappers`, `ValidationContext` in
  `AutoMapper.Configuration`, `MapperConfigurationExpression` in `AutoMapper`.
- `IObjectMapper.MapExpression` with six parameters. It has the five of 14.
- `INamingConvention.SplittingExpression`, `AddMemberConfiguration` and the builder it returns.
- `BeforeSeal`, `QueryableBinders`, `QueryableResultConverters` and the interfaces they take.
- Public constructors of `ResolutionContext`, and classes that inherit `Mapper` or
  `MapperConfiguration`.
