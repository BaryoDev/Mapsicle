# Migrating from AutoMapper

This page is about moving a real codebase, not about why you might want to. If you have forty
profiles and `IMapper` injected in thirty handlers, this is what changes and what does not.

Every **Mapsicle** sample here is compiled and executed by `tests/Mapsicle.Docs.Tests`, so one that
stops working fails the build. A migration guide whose samples quietly stopped compiling is the
documentation version of a benchmark that prints a number and exits 0.

The AutoMapper snippets are not compiled. They are there to show what you are moving away from, and
the project deliberately does not reference AutoMapper outside `tests/Mapsicle.Parity.Tests` and the
benchmarks. Treat those blocks as illustrative and the Mapsicle ones as verified.

## The one command

If you want AutoMapper gone and your code left as it is, there is a command for that. It replaces the
package with a drop-in that keeps the AutoMapper namespaces and type names, so your profiles,
`IMapper` and `ProjectTo` calls stay where they are.

```bash
dotnet tool install --global Mapsicle.Migrate
mapsicle-migrate path/to/your/repository
```

What it does, in order:

1. Reads your projects and works out the changes. It does not evaluate MSBuild to do that.
2. Stops if you have uncommitted changes, so that git can always show and undo what it did.
3. Runs your own tests. A project that uses the moved code and that no test project builds is built too.
4. Makes the changes. Only the lines that name the package change, central versions included. Formatting, line endings and
   encoding are kept. When only AutoMapper brought in a package that your code uses, such as
   `Microsoft.Extensions.Logging` with version 15, the project gets its own reference to it, on the
   version you had. The command compares the type names in that package with the ones in your code,
   and adds the reference as well when it cannot tell. The report says which of the two it was.
   The drop-in also contains `AutoMapper.Collection`, `AutoMapper.Extensions.ExpressionMapping` and
   `AutoMapper.Extensions.EnumMapping`, so a reference to one of them is replaced in the same way.
   A string that names the assembly follows it, and so does one that names the file `AutoMapper.dll`,
   unless your repository has a file by that name. The names of those three packages follow in the same
   way. The report lists the strings it was not sure about.
5. Runs your tests again and compares them by name. If a test that passed before does not pass now,
   it names the test and exits with 1. With `--rollback-on-failure` it also puts every file back.
   Some tests fail now and then, and some projects do not build twice in a row. So before it says that,
   it runs what went wrong up to three times more, and then once without the move. A test that passes all three
   times, or that also fails without the move, is named in the report and is not held against the move.

`--dry-run` prints the changes and writes nothing. `--no-verify` only edits. `--report result.md`
writes down what happened. A very large repository can take long: each project that no test project
builds is built one after the other, and the command shows how many there are. `--source` names your own feed, as a folder or as
the address of its `index.json`. `--only automapper` skips the other libraries it knows, which are described
in [moving-off-paid-libraries.md](moving-off-paid-libraries.md).

Your tests are the proof, so it is as good as they are. If no test project reaches the code that would
move, the command changes nothing unless you pass `--no-verify`.

| Exit code | Meaning |
| --: | :-- |
| 0 | Done, or nothing to move |
| 1 | The code does not build after the move, or a test that passed before does not pass |
| 2 | The command line is wrong |
| 3 | Uncommitted changes. Nothing was changed |
| 4 | Something was refused, and the report lists it. What could move without it has moved |
| 5 | The code did not build before the move, or there was no passing test to compare with. Nothing was changed |
| 70 | The tool failed |

### What it refuses

It would rather leave a project alone than move half of it. Each refusal is in the report with its
reason, and so is every project that has to stay because it shares AutoMapper types with a refused one.

- **Another package that needs AutoMapper**, such as `AutoMapper.Collection.EntityFrameworkCore`,
  `Volo.Abp.AutoMapper` or `KubernetesClient` in some versions.
  The old package would come back next to the drop-in, and every type would exist twice.
  When a newer release of that package no longer needs AutoMapper, the report names it. For two of
  them the lines to write instead are in [Two packages to replace by hand](#two-packages-to-replace-by-hand).
- **A project that only gets AutoMapper from such a package.** There is nothing in it to change, and
  the old package is still there, so the command does not call that done. It reads what NuGet
  resolved for every project, names the project and the packages that bring AutoMapper in, and exits
  with 4. It reads this again from the restore after the move. A project that was never restored is
  judged by the packages' own dependency lists.
- **`packages.config`** and references to `AutoMapper.dll` as a file. Convert them to
  `PackageReference` first.
- **The static API** from before version 9, such as `Mapper.Initialize`. The report lists the calls.
  Those versions also made maps nobody asked for, and version 9 stopped, so this is a change to look
  at by hand.
- **A few members of 9 and 10** that later versions took out, such as `Advanced.BeforeSeal`, and your
  own `IObjectMapper` classes from that time, or `INamingConvention` classes from before 12. The
  report lists the places.

Code for 9 and 10 that only names a type which moved, such as `TypePair`, gets the `using` it needs.

### Two packages to replace by hand

The drop-in has no dependency on Autofac or Entity Framework Core, so it does not contain the packages
that join AutoMapper to them. Replace the package while you are still on AutoMapper 9 to 14, run your
tests, then run the command. If the package was the only thing that brought in `AutoMapper` or
`AutoMapper.Collection`, reference that one yourself first, on the version you had.

**`AutoMapper.Contrib.Autofac.DependencyInjection`.** `builder.RegisterAutoMapper(assembly)` becomes:

```csharp
builder.RegisterAssemblyTypes(assembly).AssignableTo<Profile>().As<Profile>().SingleInstance();

foreach (var type in new[]
{
    typeof(ITypeConverter<,>), typeof(IValueResolver<,,>), typeof(IMemberValueResolver<,,,>),
    typeof(IValueConverter<,>), typeof(IMappingAction<,>)
})
{
    builder.RegisterAssemblyTypes(assembly).AsClosedTypesOf(type).AsSelf();
}

builder.Register(c => new MapperConfiguration(cfg => cfg.AddProfiles(c.Resolve<IEnumerable<Profile>>())))
    .AsSelf().As<IConfigurationProvider>().SingleInstance();

builder.Register(c => c.Resolve<MapperConfiguration>().CreateMapper(c.Resolve<IComponentContext>().Resolve))
    .As<IMapper>().InstancePerLifetimeScope();
```

It needs `using Autofac;` and `using AutoMapper;`. If you passed a configuration of your own, call it
on `cfg` before `AddProfiles`. If you passed `propertiesAutowired: true`, add `.PropertiesAutowired()`
to the first two registrations.

**`AutoMapper.Collection.EntityFrameworkCore`.** `UseEntityFrameworkCoreModel` read the keys from your
model. Name the key on each map instead:

```csharp
cfg.AddCollectionMappers();
cfg.CreateMap<OrderDto, Order>().EqualityComparison((dto, order) => dto.Id == order.Id);
```

`db.Orders.Persist(mapper).InsertOrUpdateAsync(dto)` becomes:

```csharp
var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == dto.Id);
if (order is null)
    db.Orders.Add(mapper.Map<Order>(dto));
else
    mapper.Map(dto, order);
```

`Remove` is the same query, then `db.Orders.Remove(order)` when it found one.

The rest of this page is the other road: moving to Mapsicle's own API. It is more work, and it is what
lets you delete the profiles. You can take the command first and that road later, one area at a time.

## The short version

| You have | You get |
| :------- | :------ |
| A `Profile` per area with `CreateMap` per pair | Nothing. Convention handles it. Delete them. |
| `IMapper` injected everywhere | `IMapperInstance` injected everywhere, one package to install |
| `ForMember` with a resolver | `Mapsicle.Fluent`, same shape |
| `ProjectTo<T>()` | `Mapsicle.EntityFramework`, same shape, except for a type with a `required` member |
| `AssertConfigurationIsValid()` | No direct equivalent, and see below |

The bulk of a migration is deleting configuration, not translating it.

## Registration

AutoMapper:

```csharp
services.AddAutoMapper(typeof(Startup).Assembly);
```

Mapsicle, after installing `Mapsicle.DependencyInjection`:

```csharp
services.AddMapsicle();
```

There is no assembly to scan because there is nothing to find. A type pair that was never
registered still maps.

## Injection and call sites

AutoMapper:

```csharp
public class OrderHandler
{
    private readonly IMapper _mapper;
    public OrderHandler(IMapper mapper) => _mapper = mapper;

    public OrderDto Handle(Order order) => _mapper.Map<OrderDto>(order);
}
```

Mapsicle:

```csharp
public class OrderHandler
{
    private readonly IMapperInstance _mapper;
    public OrderHandler(IMapperInstance mapper) => _mapper = mapper;

    public OrderDto Handle(Order order) => _mapper.MapTo<OrderDto>(order)!;
}
```

Two differences worth knowing. The interface is `IMapperInstance`, and the method is `MapTo` rather
than `Map`. `Map` exists but means something else here: it maps onto an existing destination, which
is AutoMapper's `Map(source, destination)` overload.

The return is nullable, because a null source maps to null rather than throwing.

For a list, name the element type rather than the list. `_mapper.Map<List<OrderDto>>(orders)` becomes:

```csharp
List<OrderDto> dtos = _mapper.MapTo<OrderDto>(orders);
```

Changing only the method name gives you a `List<List<OrderDto>>`, which does not compile (CS0029).

## Profiles and CreateMap

Most of these disappear. This AutoMapper profile:

```csharp
public class OrderProfile : Profile
{
    public OrderProfile()
    {
        CreateMap<Order, OrderDto>();
        CreateMap<Customer, CustomerDto>();
        CreateMap<Address, AddressDto>();
    }
}
```

has no Mapsicle equivalent. Matching names map by convention, including nested objects and
flattening (`Address.City` fills `AddressCity`). Delete the profile and the maps keep working.

Keep configuration only where convention is wrong:

```csharp
var config = new MapperConfiguration(c =>
    c.CreateMap<Order, OrderDto>()
        .ForMember(d => d.Total, o => o.MapFrom(s => s.Lines.Sum(l => l.Price)))
        .ForMember(d => d.InternalNote, o => o.Ignore()));

var mapper = config.CreateMapper();
```

That needs `Mapsicle.Fluent`, and the shape is close enough that most `ForMember` chains port
directly. As in AutoMapper, a configured pair applies where it is reached as a member of another
type, as an element of a `List<T>`, an array, a `HashSet<T>` or a collection interface, or as a
dictionary value, at any depth. Unlike AutoMapper, the parent does not need a `CreateMap` of its
own for that to hold. Any other destination collection, a `Queue<T>` for one, maps its elements by
convention, so an `Ignore` on the element pair does not run there. A pair with a `ConstructUsing`
keeps the object its factory returns: a nested member the factory leaves unset stays unset unless
a `ForMember` or a hook of that pair sets it, and one the factory sets is not mapped again through
its pair. The README lists what is not covered under
[Nested pairs](../README.md#nested-pairs).

## The validation difference, and it matters

AutoMapper throws when it reaches a pair you never configured, and
`AssertConfigurationIsValid()` tells you at startup which ones you missed. That safety net exists
because forgetting a `CreateMap` is the most common AutoMapper bug.

Mapsicle has no such failure mode, because there is nothing to forget. It also means there is no
startup check that catches a destination property you expected to be filled and which is not.

What it offers instead is per-pair:

```csharp
Mapper.AssertMappingValid<Order, OrderDto>();       // throws, listing unmapped members
var unmapped = Mapper.GetUnmappedProperties<Order, OrderDto>();
```

If your team relied on `AssertConfigurationIsValid()` as a release gate, put
`AssertMappingValid` for the pairs you care about into a test. That is a real change in habit, not
a like-for-like swap.

## Behaviour differences a migration will actually hit

**Cycles.** AutoMapper finds a cycle in your maps and keeps the reference, with no configuration.
Mapsicle returns the destination default for the member that points back at an instance already being
mapped, and two references to the same object become two mapped objects. If you need either, set
`Mapper.PreserveReferences = true`.

**Very deep graphs.** A graph with no cycle in it maps whole, or throws an `InvalidOperationException`
you can catch where the thread's stack cannot hold it. It does not overflow the stack and it does not
come back cut short.

**Unconfigured pairs.** AutoMapper throws. Mapsicle maps by convention. Code that relied on the
throw as a signal loses that signal.

**Wrong-typed dictionary values.** Since 2.0.0 they are dropped rather than parsed, matching the
object path. Set `Mapper.CoerceDictionaryValues = true` if you were relying on parsing.

**Shallow copy.** A destination member that can hold the source instance receives that instance
rather than a copy, so mutating the source afterwards reaches into the destination. AutoMapper
behaves the same way, so this is usually not a change, but it is worth knowing if you map onto
long-lived entities.

## Where Mapsicle is the wrong answer

The comparison table in the README is the honest one and it is worth reading before committing to a
migration. In short:

- If every pair is known at compile time and you are willing to declare them, Mapperly is 2.5x to
  3x faster and generates code with no runtime apparatus at all.
- If collection throughput at around a hundred elements is what your workload is bound by, Mapperly
  beats both by about 12 percent. Mapsicle is ahead of AutoMapper there, 1.20x on x64 and 1.09x on
  arm64, because a `List<T>` is mapped by a loop compiled for its element type. Arrays, and lists
  whose element type is `object`, an interface or abstract, keep an older loop and do not get that.
  At ten thousand elements Mapsicle is 2.36x faster, because AutoMapper allocates enough more to
  reach generation 2 collections. All of it is measured and it is in the README.
- If you configure with `Mapsicle.Fluent` rather than the static API, a complex object costs about
  1.03x AutoMapper and a hundred of them about 1.22x, because the fluent path maps a collection
  element by element rather than through that compiled loop. The static API is the one the fast
  numbers describe.
- If you need NativeAOT, only pairs declared with `[MapsicleGenerate]` or found by
  `[MapsicleGenerateAll]` map, and only through `MapTo`. Scalar conversions such as `int` to `long`
  or an enum to `int` still work without a declaration. Any other pair throws
  `NotSupportedException` at first use, so a pair you forgot to declare fails at run time, not at
  build time.

Mapsicle wins where the shapes are not all known when you compile, where the licence has to be
permissive, and where you would rather not write a `CreateMap` per pair.

## ProjectTo and required members

`ProjectTo<T>()` in `Mapsicle.EntityFramework` asks for a type that `new T()` can create. A type with
a `required` member is not one, so the call does not compile (CS9040). Write that projection out as a
`Select`, or remove `required` from the type. `MapTo<T>()` has no such limit.

## Suggested order for a large codebase

1. Install `Mapsicle.DependencyInjection` and call `AddMapsicle()` alongside the AutoMapper
   registration. Both can coexist.
2. Move one handler. Change `IMapper` to `IMapperInstance` and `Map<T>` to `MapTo<T>`.
3. Write `AssertMappingValid` tests for the pairs that handler uses, so you find convention
   mismatches now rather than in production.
4. Repeat by area. Delete each profile once nothing references it.
5. Remove the AutoMapper package last, and let the licence-boundary question go away with it.
