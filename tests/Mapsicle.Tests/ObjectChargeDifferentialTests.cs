using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>Switches static settings, so nothing else in the assembly runs beside it.</summary>
    [CollectionDefinition("ObjectChargeDifferential", DisableParallelization = true)]
    public class ObjectChargeDifferentialCollection
    {
    }

    /// <summary>
    /// Every destination object a call builds is counted against <see cref="Mapper.MaxObjectsPerCall"/>.
    /// Each test destination counts its own construction, so a path that builds without counting
    /// shows here whatever shape, door or setting takes it. For each case: mapped under the
    /// default, a limit just under what was built must stop the call, and a limit of a third must
    /// stop it with at most that many objects built and a fixed slack for the roots.
    /// </summary>
    [Collection("ObjectChargeDifferential")]
    public class ObjectChargeDifferentialTests
    {
        public static int Built;

        public class DfDto { public DfDto() { Interlocked.Increment(ref Built); } }

        public class DfLeaf { public int X { get; set; } }
        public class DfLeafDto : DfDto { public int X { get; set; } }

        public class DfCtorLeafDto
        {
            public DfCtorLeafDto(int x) { X = x; Interlocked.Increment(ref Built); }
            public int X { get; }
        }

        public struct DfBox { public DfLeaf? Leaf { get; set; } }
        public struct DfBoxDto { public DfLeafDto? Leaf { get; set; } }

        public class DfNode { public List<DfNode> Links { get; set; } = new(); public List<DfLeaf> Items { get; set; } = new(); }
        public class DfNodeDto : DfDto { public List<DfNodeDto> Links { get; set; } = new(); public List<DfLeafDto> Items { get; set; } = new(); }

        // Distinct types linked through list members: each level lists the next one several times.
        public class DfL0 { public List<DfL1> Next { get; set; } = new(); }
        public class DfL1 { public List<DfL2> Next { get; set; } = new(); }
        public class DfL2 { public List<DfL3> Next { get; set; } = new(); }
        public class DfL3 { public List<DfLeaf> Next { get; set; } = new(); }
        public class DfL0Dto : DfDto { public List<DfL1Dto> Next { get; set; } = new(); }
        public class DfL1Dto : DfDto { public List<DfL2Dto> Next { get; set; } = new(); }
        public class DfL2Dto : DfDto { public List<DfL3Dto> Next { get; set; } = new(); }
        public class DfL3Dto : DfDto { public List<DfLeafDto> Next { get; set; } = new(); }

        /// <summary>The root of every shape: one member of each kind, most of them empty.</summary>
        public class DfRoot
        {
            public List<DfLeaf> Items { get; set; } = new();
            public DfLeaf[] Array { get; set; } = System.Array.Empty<DfLeaf>();
            public Dictionary<int, DfLeaf> ByKey { get; set; } = new();
            public List<DfBox> Boxes { get; set; } = new();
            public List<DfLeaf> Ctor { get; set; } = new();
            public List<List<DfLeaf>> Rows { get; set; } = new();
            public DfNode? Graph { get; set; }
            public DfL0? Ladder { get; set; }
        }

        public class DfRootDto : DfDto
        {
            public List<DfLeafDto> Items { get; set; } = new();
            public DfLeafDto[] Array { get; set; } = System.Array.Empty<DfLeafDto>();
            public Dictionary<int, DfLeafDto> ByKey { get; set; } = new();
            public List<DfBoxDto> Boxes { get; set; } = new();
            public List<DfCtorLeafDto> Ctor { get; set; } = new();
            public List<List<DfLeafDto>> Rows { get; set; } = new();
            public DfNodeDto? Graph { get; set; }
            public DfL0Dto? Ladder { get; set; }
        }

        public enum Kind { Plain, Array, Dictionary, Boxes, Constructed, Rows, Graph, Ladder }

        public enum DfDoor { CoreUntyped, CoreTyped, CoreOnto, CoreList, CoreTypedList, FactoryUntyped, FactoryOnto, FactoryList }

        private static List<DfLeaf> Leaves(int n) => Enumerable.Range(0, n).Select(i => new DfLeaf { X = i }).ToList();

        internal static DfRoot Shape(Kind kind, int size)
        {
            var root = new DfRoot();
            switch (kind)
            {
                case Kind.Plain: root.Items = Leaves(size * 20); break;
                case Kind.Array: root.Array = Leaves(size * 20).ToArray(); break;
                case Kind.Dictionary: root.ByKey = Leaves(size * 20).ToDictionary(leaf => leaf.X); break;
                case Kind.Boxes: root.Boxes = Leaves(size * 20).Select(leaf => new DfBox { Leaf = leaf }).ToList(); break;
                case Kind.Constructed: root.Ctor = Leaves(size * 20); break;
                case Kind.Rows: root.Rows = Enumerable.Range(0, size * 4).Select(_ => Leaves(5)).ToList(); break;
                case Kind.Graph:
                    var nodes = Enumerable.Range(0, 4).Select(_ => new DfNode { Items = Leaves(size * 2) }).ToArray();
                    foreach (var from in nodes)
                    {
                        foreach (var to in nodes)
                        {
                            if (from != to) from.Links.Add(to);
                        }
                    }

                    root.Graph = nodes[0];
                    break;
                case Kind.Ladder:
                    var l3 = new DfL3 { Next = Leaves(2) };
                    var l2 = new DfL2 { Next = Enumerable.Repeat(l3, size + 1).ToList() };
                    var l1 = new DfL1 { Next = Enumerable.Repeat(l2, 3).ToList() };
                    root.Ladder = new DfL0 { Next = Enumerable.Repeat(l1, 3).ToList() };
                    break;
            }

            return root;
        }

        private static object? Map(DfDoor door, DfRoot root, int? limit, bool preserve, IMapperInstance? factory)
        {
            factory ??= MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit ?? Mapper.DefaultMaxObjectsPerCall, PreserveReferences = preserve });
            var saved = Mapper.MaxObjectsPerCall;
            if (limit is int l) Mapper.MaxObjectsPerCall = l;
            try
            {
                switch (door)
                {
                    case DfDoor.CoreUntyped: return Mapper.MapTo<DfRootDto>(root);
                    case DfDoor.CoreTyped: return root.MapTo<DfRoot, DfRootDto>();
                    case DfDoor.CoreOnto: return root.Map(new DfRootDto());
                    case DfDoor.CoreList: return ((IEnumerable)new List<DfRoot> { root, root }).MapTo<DfRootDto>();
                    case DfDoor.CoreTypedList: return new List<DfRoot> { root, root }.MapTo<DfRoot, DfRootDto>();
                    case DfDoor.FactoryUntyped: return factory.MapTo<DfRootDto>(root);
                    case DfDoor.FactoryOnto: return factory.Map(root, new DfRootDto());
                    case DfDoor.FactoryList: return factory.MapTo<DfRootDto>((IEnumerable)new List<DfRoot> { root, root });
                }

                return null;
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        private static bool Stops(Action map)
        {
            try
            {
                map();
                return false;
            }
            catch (Exception e) when (Mapper.FindLimit(e, 0) != null)
            {
                return true;
            }
        }

        // The roots a door is handed and builds at the top: the root, or each of two list items,
        // and the onto door's destination, built by the test.
        private const int Slack = 3;

        [Fact]
        public void NoPathBuildsAnObjectItDoesNotCount()
        {
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            try
            {
                foreach (var kind in Enum.GetValues(typeof(Kind)).Cast<Kind>())
                    foreach (var size in new[] { 1, 3, 8, 20, 50 })
                        foreach (var preserve in new[] { false, true })
                            foreach (var lru in new[] { false, true })
                                foreach (var warm in new[] { false, true })
                                    foreach (var door in Enum.GetValues(typeof(DfDoor)).Cast<DfDoor>())
                                    {
                                        cases++;
                                        Mapper.PreserveReferences = preserve;
                                        Mapper.UseLruCache = lru;
                                        var root = Shape(kind, size);
                                        var factory = warm ? MapperFactory.Create(new MapperOptions { PreserveReferences = preserve }) : null;
                                        var name = $"{kind} size {size} {door} preserve={preserve} lru={lru} warm={warm}";

                                        if (!warm) Mapper.ClearCache();
                                        Built = 0;
                                        var result = Map(door, root, null, preserve, factory);
                                        var built = Built;

                                        // What was built and what had no object built for it: the call counted no more.
                                        if (!warm) Mapper.ClearCache();
                                        var over = built + Unbuilt(result) + Slack;
                                        if (Stops(() => Map(door, root, over, preserve, warm ? Limited(over, preserve, kind) : null)))
                                        {
                                            failures.Add($"{name}: built {built}, stopped at {over}, so something was counted twice");
                                            continue;
                                        }

                                        if (built <= Slack + 1) continue;

                                        // Just under what was built: the call counted at least that much, so it stops.
                                        if (!warm) Mapper.ClearCache();
                                        var under = built - Slack - 1;
                                        if (!Stops(() => Map(door, root, under, preserve, warm ? Limited(under, preserve, kind) : null)))
                                        {
                                            failures.Add($"{name}: built {built}, not stopped at {under}");
                                            continue;
                                        }

                                        // A third: stopped, with no more built than the limit and the roots.
                                        if (!warm) Mapper.ClearCache();
                                        var third = Math.Max(1, built / 3);
                                        Built = 0;
                                        var stopped = Stops(() => Map(door, root, third, preserve, warm ? Limited(third, preserve, kind) : null));
                                        if (!stopped || Built > third + Slack) failures.Add($"{name}: built {Built} under a limit of {third}, stopped={stopped}");
                                    }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 2_560, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(2000)));
        }

        public class DfHold<T> { public T? Value { get; set; } }
        public class DfHoldDto<T> : DfDto { public T? Value { get; set; } }

        public class DfGen { public int X { get; set; } }
        public class DfGenDto : DfDto { public int X { get; set; } }
        public class DfGenNode { public List<DfGenNode> Kids { get; set; } = new(); }
        public class DfGenNodeDto : DfDto { public List<DfGenNodeDto> Kids { get; set; } = new(); }

        /// <summary>A shape: how to build its source, its pair, and how many plain items sit directly in it.</summary>
        public sealed class Form
        {
            public Form(string name, Type source, Type destination, Func<int, object> make, Func<int, int> plainItems)
            {
                Name = name; Source = source; Destination = destination; Make = make; PlainItems = plainItems;
            }

            public string Name { get; }
            public Type Source { get; }
            public Type Destination { get; }
            public Func<int, object> Make { get; }
            public Func<int, int> PlainItems { get; }
        }

        private static DfGenNode GenTree(int levels)
        {
            var node = new DfGenNode();
            if (levels > 0) node.Kids = Enumerable.Range(0, 3).Select(_ => GenTree(levels - 1)).ToList();
            return node;
        }

        private static readonly object GeneratedOnce = new();
        private static bool _generated;

        /// <summary>Generated pairs, registered as the source generator's module initializer would.</summary>
        private static void RegisterGeneratedPairs()
        {
            lock (GeneratedOnce)
            {
                if (_generated) return;
                Mapper.RegisterGenerated<DfGen, DfGenDto>(s => new DfGenDto { X = s.X }, requiresDepthTracking: false);
                Mapper.RegisterGenerated<DfGenNode, DfGenNodeDto>(
                    s => new DfGenNodeDto { Kids = s.Kids.MapTo<DfGenNode, DfGenNodeDto>() }, requiresDepthTracking: true);
                _generated = true;
            }
        }

        internal static IEnumerable<Form> Forms()
        {
            int n(int size) => size * 20;
            yield return new Form("leaves", typeof(List<DfLeaf>), typeof(List<DfLeafDto>), size => Leaves(n(size)), n);
            yield return new Form("array", typeof(DfLeaf[]), typeof(DfLeafDto[]), size => Leaves(n(size)).ToArray(), n);
            yield return new Form("dictionary", typeof(Dictionary<int, DfLeaf>), typeof(Dictionary<int, DfLeafDto>), size => Leaves(n(size)).ToDictionary(l => l.X), n);
            yield return new Form("boxes", typeof(List<DfBox>), typeof(List<DfBoxDto>), size => Leaves(n(size)).Select(l => new DfBox { Leaf = l }).ToList(), _ => 0);
            yield return new Form("constructed", typeof(List<DfLeaf>), typeof(List<DfCtorLeafDto>), size => Leaves(n(size)), n);
            yield return new Form("list of lists", typeof(List<List<DfLeaf>>), typeof(List<List<DfLeafDto>>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5)).ToList(), _ => 0);
            yield return new Form("dictionary of lists", typeof(Dictionary<int, List<DfLeaf>>), typeof(Dictionary<int, List<DfLeafDto>>), size => Enumerable.Range(0, size * 4).ToDictionary(i => i, _ => Leaves(5)), _ => 0);
            yield return new Form("list of arrays", typeof(List<DfLeaf[]>), typeof(List<DfLeafDto[]>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5).ToArray()).ToList(), _ => 0);
            yield return new Form("list of dictionaries", typeof(List<Dictionary<int, DfLeaf>>), typeof(List<Dictionary<int, DfLeafDto>>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5).ToDictionary(l => l.X)).ToList(), _ => 0);
            yield return new Form("graph", typeof(DfNode), typeof(DfNodeDto), size => Shape(Kind.Graph, size).Graph!, _ => 0);
            yield return new Form("ladder", typeof(DfL0), typeof(DfL0Dto), size => Shape(Kind.Ladder, size).Ladder!, _ => 0);
            yield return new Form("generated", typeof(List<DfGen>), typeof(List<DfGenDto>), size => Enumerable.Range(0, n(size)).Select(i => new DfGen { X = i }).ToList(), n);
            yield return new Form("generated tree", typeof(DfGenNode), typeof(DfGenNodeDto), size => GenTree(size < 5 ? 3 : 5), _ => 0);
        }

        public enum Placement { Root, Member, ListItem, DictionaryValue }

        private static Type? ElementOf(Type type) =>
            type.IsArray ? type.GetElementType()
            : type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(List<>) || type.GetGenericTypeDefinition() == typeof(IEnumerable<>)) ? type.GetGenericArguments()[0]
            : null;

        private static MethodInfo Find(Type owner, string name, int arity, Func<ParameterInfo[], bool> match) =>
            owner.GetMethods().Single(m => m.Name == name && m.IsGenericMethodDefinition && m.GetGenericArguments().Length == arity && match(m.GetParameters()));

        private static readonly MethodInfo CoreObject = Find(typeof(Mapper), "MapTo", 1, p => p.Length == 1 && p[0].ParameterType == typeof(object));
        private static readonly MethodInfo CoreTyped = Find(typeof(Mapper), "MapTo", 2, p => p.Length == 1 && p[0].ParameterType.IsGenericParameter);
        private static readonly MethodInfo CoreList = Find(typeof(Mapper), "MapTo", 1, p => p.Length == 1 && p[0].ParameterType == typeof(IEnumerable));
        private static readonly MethodInfo CoreTypedList = Find(typeof(Mapper), "MapTo", 2, p => p.Length == 1 && p[0].ParameterType.IsGenericType && p[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        private static readonly MethodInfo CoreOnto = Find(typeof(Mapper), "Map", 1, p => p.Length == 2 && p[0].ParameterType == typeof(object));
        private static readonly MethodInfo FactoryObject = Find(typeof(IMapperInstance), "MapTo", 1, p => p.Length == 1 && p[0].ParameterType == typeof(object));
        private static readonly MethodInfo FactoryList = Find(typeof(IMapperInstance), "MapTo", 1, p => p.Length == 1 && p[0].ParameterType == typeof(IEnumerable));
        private static readonly MethodInfo FactoryOnto = Find(typeof(IMapperInstance), "Map", 1, p => p.Length == 2 && p[0].ParameterType == typeof(object));

        /// <summary>The doors a placed shape can go through, each a map of one call.</summary>
        private static IEnumerable<(string Door, Func<IMapperInstance, object?> Map)> DoorsFor(object source, Type sourceType, Type destType)
        {
            yield return ("core object", _ => CoreObject.MakeGenericMethod(destType).Invoke(null, new[] { source }));
            yield return ("core typed", _ => CoreTyped.MakeGenericMethod(sourceType, destType).Invoke(null, new[] { source }));
            yield return ("factory object", f => FactoryObject.MakeGenericMethod(destType).Invoke(f, new[] { source }));
            if (ElementOf(sourceType) is { } sourceElement && ElementOf(destType) is { } destElement)
            {
                yield return ("core list", _ => CoreList.MakeGenericMethod(destElement).Invoke(null, new[] { source }));
                yield return ("core typed list", _ => CoreTypedList.MakeGenericMethod(sourceElement, destElement).Invoke(null, new[] { source }));
                yield return ("factory list", f => FactoryList.MakeGenericMethod(destElement).Invoke(f, new[] { source }));
            }

            if (!typeof(IEnumerable).IsAssignableFrom(destType) && destType.GetConstructor(Type.EmptyTypes) != null)
            {
                yield return ("core onto", _ => CoreOnto.MakeGenericMethod(destType).Invoke(null, new[] { source, Activator.CreateInstance(destType) }));
                yield return ("factory onto", f => FactoryOnto.MakeGenericMethod(destType).Invoke(f, new[] { source, Activator.CreateInstance(destType) }));
            }
        }

        /// <summary>A shape placed: its source, its pair, and how many objects the door may build uncounted.</summary>
        private static (object Source, Type SourceType, Type DestType, int Free) Place(Form form, Placement placement, int size)
        {
            object Two(Type listType, object item)
            {
                var list = (IList)Activator.CreateInstance(listType)!;
                list.Add(item);
                list.Add(form.Make(size));
                return list;
            }

            switch (placement)
            {
                case Placement.Root:
                    return (form.Make(size), form.Source, form.Destination, 1);
                case Placement.Member:
                    var holder = Activator.CreateInstance(typeof(DfHold<>).MakeGenericType(form.Source))!;
                    holder.GetType().GetProperty("Value")!.SetValue(holder, form.Make(size));
                    return (holder, holder.GetType(), typeof(DfHoldDto<>).MakeGenericType(form.Destination), 1);
                case Placement.ListItem:
                    var listType = typeof(List<>).MakeGenericType(form.Source);
                    return (Two(listType, form.Make(size)), listType, typeof(List<>).MakeGenericType(form.Destination), 1);
                default:
                    var dictionaryType = typeof(Dictionary<,>).MakeGenericType(typeof(int), form.Source);
                    var dictionary = (IDictionary)Activator.CreateInstance(dictionaryType)!;
                    dictionary.Add(0, form.Make(size));
                    dictionary.Add(1, form.Make(size));
                    return (dictionary, dictionaryType, typeof(Dictionary<,>).MakeGenericType(typeof(int), form.Destination), 1);
            }
        }

        private static bool Stops(Func<IMapperInstance, object?> map, IMapperInstance factory, int limit)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = limit;
            try
            {
                return Stops(() => map(factory));
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        /// <summary>
        /// The most a result may cost beyond the objects it built: each collection element with no
        /// object built for it, such as a null, a converted scalar or a refused repeat, and each
        /// reference to an object the call had already built. A test object built once costs
        /// one, so a call charged more than this charged some object twice.
        /// </summary>
        private static int Unbuilt(object? result)
        {
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

            int Member(object? value) =>
                value is DfDto dto ? Visit(dto)
                : value is IEnumerable collection && value is not string ? Elements(collection)
                : 0;

            int Element(object? value) =>
                value is DfDto dto ? Visit(dto)
                : value is IEnumerable collection && value is not string ? 1 + Elements(collection)
                : 1;

            int Elements(IEnumerable collection)
            {
                var sum = 0;
                if (collection is IDictionary dictionary)
                {
                    foreach (var value in dictionary.Values) sum += Element(value);
                }
                else
                {
                    foreach (var value in collection) sum += Element(value);
                }

                return sum;
            }

            int Visit(DfDto dto)
            {
                if (!seen.Add(dto)) return 1;
                var sum = 0;
                foreach (var property in dto.GetType().GetProperties())
                {
                    if (property.GetIndexParameters().Length == 0) sum += Member(property.GetValue(dto));
                }

                return sum;
            }

            return Member(result);
        }

        /// <summary>How many elements the lazy sources of one case have handed out.</summary>
        public sealed class Pulled
        {
            public int Count;
        }

        private static IEnumerable<int> LazyInts(Pulled pulled, int n)
        {
            for (var i = 0; i < n; i++)
            {
                pulled.Count++;
                yield return i;
            }
        }

        private static IEnumerable<DfLeaf> LazyLeaves(Pulled pulled, int n)
        {
            for (var i = 0; i < n; i++)
            {
                pulled.Count++;
                yield return new DfLeaf { X = i };
            }
        }

        private const int Scalars = 3_000;

        private static bool IsCollectionType(Type? type) =>
            type != null && type != typeof(string) && typeof(IEnumerable).IsAssignableFrom(type);

        /// <summary>
        /// The typed door maps a collection pair member by member, into an empty collection: it
        /// converts no element, so there is no work to count.
        /// </summary>
        private static bool ConvertsNothing(string door, Type sourceType) =>
            (door == "core typed" && IsCollectionType(sourceType))
            || (door == "core typed list" && IsCollectionType(ElementOf(sourceType)));

        /// <summary>Collections of scalars that each element has to be converted into.</summary>
        internal static IEnumerable<Form> ConvertedForms(Pulled pulled)
        {
            yield return new Form("converted list", typeof(List<int>), typeof(List<long>), _ => Enumerable.Range(0, Scalars).ToList(), _ => 0);
            yield return new Form("converted array", typeof(int[]), typeof(long[]), _ => Enumerable.Range(0, Scalars).ToArray(), _ => 0);
            yield return new Form("converted set", typeof(HashSet<int>), typeof(HashSet<long>), _ => new HashSet<int>(Enumerable.Range(0, Scalars)), _ => 0);
            yield return new Form("converted dictionary", typeof(Dictionary<int, int>), typeof(Dictionary<int, long>), _ => Enumerable.Range(0, Scalars).ToDictionary(i => i), _ => 0);
            yield return new Form("lazy converted", typeof(IEnumerable<int>), typeof(List<long>), _ => LazyInts(pulled, Scalars), _ => 0);
        }

        [Fact]
        public void EveryCollectionBuiltElementByElementIsCountedWhereverItSits()
        {
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            var pulled = new Pulled();
            const int limit = Scalars / 3;
            try
            {
                foreach (var form in ConvertedForms(pulled))
                    foreach (var placement in Enum.GetValues(typeof(Placement)).Cast<Placement>())
                        foreach (var preserve in new[] { false, true })
                            foreach (var lru in new[] { false, true })
                            {
                                Mapper.PreserveReferences = preserve;
                                Mapper.UseLruCache = lru;
                                Mapper.ClearCache();
                                var (source, sourceType, destType, _) = Place(form, placement, 1);
                                foreach (var (door, map) in DoorsFor(source, sourceType, destType))
                                {
                                    if (ConvertsNothing(door, sourceType)) continue;
                                    cases++;
                                    var name = $"{form.Name} as {placement} through {door} preserve={preserve} lru={lru}";
                                    Built = 0;
                                    var result = map(MapperFactory.Create(new MapperOptions { PreserveReferences = preserve }));
                                    var over = Built + Unbuilt(result) + Slack;
                                    if (Stops(map, MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = over, PreserveReferences = preserve }), over))
                                        failures.Add($"{name}: stopped at {over}, so something was counted twice");
                                    var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit, PreserveReferences = preserve });
                                    pulled.Count = 0;
                                    if (!Stops(map, factory, limit)) failures.Add($"{name}: {Scalars} elements converted under a limit of {limit}");
                                    else if (pulled.Count > limit + Slack) failures.Add($"{name}: pulled {pulled.Count} under a limit of {limit}");
                                }
                            }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 280, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(2000)));
        }

        [Fact]
        public void ACollectionHandedOverWholeIsNotCounted()
        {
            var ints = new DfHold<List<int>> { Value = Enumerable.Range(0, 100_000).ToList() };
            var array = new DfHold<int[]> { Value = Enumerable.Range(0, 100_000).ToArray() };
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = 10;
            try
            {
                Assert.Same(ints.Value, ints.MapTo<DfHoldDto<List<int>>>()!.Value);
                Assert.Same(array.Value, array.MapTo<DfHold<int[]>, DfHoldDto<int[]>>()!.Value);
                var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = 10 });
                Assert.Same(ints.Value, factory.MapTo<DfHoldDto<List<int>>>(ints)!.Value);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        [Fact]
        public void TheItemsOfARootListAreCountedOnEveryListDoor()
        {
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            const int limit = 1_000;
            const int endless = 200_000;
            try
            {
                foreach (var lazy in new[] { false, true })
                    foreach (var preserve in new[] { false, true })
                        foreach (var lru in new[] { false, true })
                        {
                            Mapper.PreserveReferences = preserve;
                            Mapper.UseLruCache = lru;
                            Mapper.ClearCache();
                            var pulled = new Pulled();
                            object source = lazy ? LazyLeaves(pulled, endless) : Leaves(3 * limit);
                            var sourceType = lazy ? typeof(IEnumerable<DfLeaf>) : typeof(List<DfLeaf>);
                            foreach (var (door, map) in DoorsFor(source, sourceType, typeof(List<DfLeafDto>)))
                            {
                                if (ConvertsNothing(door, sourceType)) continue;
                                cases++;
                                var name = $"{(lazy ? "lazy" : "list")} root through {door} preserve={preserve} lru={lru}";
                                var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit, PreserveReferences = preserve });
                                pulled.Count = 0;
                                if (!Stops(map, factory, limit)) failures.Add($"{name}: not stopped at {limit}");
                                else if (pulled.Count > limit + Slack) failures.Add($"{name}: pulled {pulled.Count} under a limit of {limit}");
                            }
                        }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 40, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures));
        }

        public class DfFill<T> { public IEnumerable<T>? Items { get; set; } }
        public class DfFillDto<T> : DfDto { public List<T> Items { get; } = new(); }

        /// <summary>Sources for a collection with no setter, which is filled in place element by element.</summary>
        private static IEnumerable<(string Name, Type SourceType, Type DestType, Func<object> Make)> FillForms(Pulled pulled)
        {
            yield return ("leaves", typeof(DfFill<DfLeaf>), typeof(DfFillDto<DfLeafDto>), () => new DfFill<DfLeaf> { Items = Leaves(Scalars) });
            yield return ("converted", typeof(DfFill<int>), typeof(DfFillDto<long>), () => new DfFill<int> { Items = Enumerable.Range(0, Scalars).ToList() });
            yield return ("lazy converted", typeof(DfFill<int>), typeof(DfFillDto<long>), () => new DfFill<int> { Items = LazyInts(pulled, Scalars) });
        }

        /// <summary>Whether the map stops with the static limit set apart from the factory's.</summary>
        private static bool StopsUnderStatic(Func<IMapperInstance, object?> map, IMapperInstance factory, int staticLimit)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = staticLimit;
            try
            {
                return Stops(() => map(factory));
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
            }
        }

        [Fact]
        public void AGetterOnlyCollectionIsCountedByTheMapperThatOwnsTheCall()
        {
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            var pulled = new Pulled();
            const int limit = Scalars / 3;
            try
            {
                foreach (var (formName, holderType, holderDto, make) in FillForms(pulled))
                    foreach (var asItem in new[] { false, true })
                        foreach (var preserve in new[] { false, true })
                            foreach (var lru in new[] { false, true })
                            {
                                Mapper.PreserveReferences = preserve;
                                Mapper.UseLruCache = lru;
                                Mapper.ClearCache();
                                object source = make();
                                var sourceType = holderType;
                                var destType = holderDto;
                                if (asItem)
                                {
                                    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(holderType))!;
                                    list.Add(source);
                                    list.Add(make());
                                    source = list;
                                    sourceType = list.GetType();
                                    destType = typeof(List<>).MakeGenericType(holderDto);
                                }

                                foreach (var (door, map) in DoorsFor(source, sourceType, destType))
                                {
                                    if (ConvertsNothing(door, sourceType)) continue;
                                    cases++;
                                    var name = $"{formName} {(asItem ? "as a list item" : "as the root")} through {door} preserve={preserve} lru={lru}";

                                    Built = 0;
                                    var result = map(MapperFactory.Create(new MapperOptions { PreserveReferences = preserve }));
                                    var over = Built + Unbuilt(result) + Slack;
                                    if (StopsUnderStatic(map, MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = over, PreserveReferences = preserve }), over))
                                        failures.Add($"{name}: stopped at {over}, so something was counted twice");

                                    // Only the mapper that owns the call has the low limit: the other's is the default.
                                    var owned = door.StartsWith("factory", StringComparison.Ordinal);
                                    var factory = MapperFactory.Create(new MapperOptions
                                    {
                                        MaxObjectsPerCall = owned ? limit : Mapper.DefaultMaxObjectsPerCall,
                                        PreserveReferences = preserve,
                                    });
                                    pulled.Count = 0;
                                    if (!StopsUnderStatic(map, factory, owned ? Mapper.DefaultMaxObjectsPerCall : limit))
                                        failures.Add($"{name}: {Scalars} elements filled under a limit of {limit}");
                                    else if (pulled.Count > limit + Slack) failures.Add($"{name}: pulled {pulled.Count} under a limit of {limit}");
                                }
                            }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 80, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures));
        }

        [Fact]
        public void AGetterOnlyCollectionIsFilledWithTheFactorysSettings()
        {
            var savedPreserve = Mapper.PreserveReferences;
            Mapper.PreserveReferences = false;
            try
            {
                // A node can reach its own type, so with the factory's PreserveReferences on, the
                // node held twice is one copy. The static mapper has it off and makes two.
                var node = new DfNode();
                var holder = new DfFill<DfNode> { Items = new List<DfNode> { node, node } };
                var factory = MapperFactory.Create(new MapperOptions { PreserveReferences = true });

                var built = factory.MapTo<DfFillDto<DfNodeDto>>(holder)!;
                Assert.Same(built.Items[0], built.Items[1]);

                var onto = factory.Map(holder, new DfFillDto<DfNodeDto>());
                Assert.Same(onto.Items[0], onto.Items[1]);
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
            }
        }

        public class DfOrder { public List<DfLeaf> Lines { get; set; } = new(); }
        public class DfOrderDto : DfDto { public List<DfLeafDto> Lines { get; set; } = new(); }

        /// <summary>Whether the map runs whole under this limit, static and factory alike.</summary>
        private static bool MapsUnder(int limit, Func<IMapperInstance, object?> map) =>
            !Stops(map, MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit }), limit);

        [Fact]
        public void EachObjectBuiltCostsOneWhereverItSits()
        {
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            try
            {
                foreach (var lru in new[] { false, true })
                {
                    Mapper.UseLruCache = lru;
                    Mapper.ClearCache();

                    // A list of 1,000 plain items costs 1,000, so the default admits a million.
                    var leaves = Leaves(1_000);
                    foreach (var (door, map) in DoorsFor(leaves, typeof(List<DfLeaf>), typeof(List<DfLeafDto>)))
                    {
                        if (ConvertsNothing(door, typeof(List<DfLeaf>))) continue;
                        if (!MapsUnder(1_000, map)) failures.Add($"1,000 leaves through {door} lru={lru}: stopped at 1,000");
                        if (MapsUnder(999, map)) failures.Add($"1,000 leaves through {door} lru={lru}: not stopped at 999");
                    }

                    // An order with five lines costs six.
                    var orders = Enumerable.Range(0, 10).Select(_ => new DfOrder { Lines = Leaves(5) }).ToList();
                    foreach (var (door, map) in DoorsFor(orders, typeof(List<DfOrder>), typeof(List<DfOrderDto>)))
                    {
                        if (ConvertsNothing(door, typeof(List<DfOrder>))) continue;
                        if (!MapsUnder(60, map)) failures.Add($"10 orders through {door} lru={lru}: stopped at 60");
                        if (MapsUnder(59, map)) failures.Add($"10 orders through {door} lru={lru}: not stopped at 59");
                    }
                }

                // Each converted scalar has no object built for it and costs one, so two million throw.
                var ints = new DfHold<List<int>> { Value = Enumerable.Range(0, 2_000_000).ToList() };
                foreach (var (door, map) in DoorsFor(ints, ints.GetType(), typeof(DfHoldDto<List<long>>)))
                {
                    if (MapsUnder(Mapper.DefaultMaxObjectsPerCall, map)) failures.Add($"2,000,000 ints through {door}: not stopped by the default");
                }
            }
            finally
            {
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }

        private static IEnumerable<DfLeaf?> LazyNullsThenLeaves(Pulled pulled, int nulls, int leaves)
        {
            for (var i = 0; i < nulls; i++)
            {
                pulled.Count++;
                yield return null;
            }

            for (var i = 0; i < leaves; i++)
            {
                pulled.Count++;
                yield return new DfLeaf { X = i };
            }
        }

        [Fact]
        public void AListOfNullsIsCountedOnEveryListDoor()
        {
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            const int limit = 1_000;
            try
            {
                foreach (var (nulls, leaves) in new[] { (200_000, 0), (1_000_000, 10) })
                    foreach (var preserve in new[] { false, true })
                        foreach (var lru in new[] { false, true })
                        {
                            Mapper.PreserveReferences = preserve;
                            Mapper.UseLruCache = lru;
                            Mapper.ClearCache();
                            var pulled = new Pulled();
                            var source = LazyNullsThenLeaves(pulled, nulls, leaves);
                            var sourceType = typeof(IEnumerable<DfLeaf>);
                            foreach (var (door, map) in DoorsFor(source, sourceType, typeof(List<DfLeafDto>)))
                            {
                                if (ConvertsNothing(door, sourceType)) continue;
                                cases++;
                                var name = $"{nulls} nulls then {leaves} leaves through {door} preserve={preserve} lru={lru}";
                                var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit, PreserveReferences = preserve });
                                pulled.Count = 0;
                                if (!Stops(map, factory, limit)) failures.Add($"{name}: not stopped at {limit}");
                                else if (pulled.Count > limit + Slack) failures.Add($"{name}: pulled {pulled.Count} under a limit of {limit}");
                            }
                        }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 40, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures));
        }

        [Fact]
        public void EveryShapeIsCountedWhereverItSits()
        {
            RegisterGeneratedPairs();
            var savedPreserve = Mapper.PreserveReferences;
            var savedLru = Mapper.UseLruCache;
            var failures = new List<string>();
            var cases = 0;
            try
            {
                foreach (var form in Forms())
                    foreach (var placement in Enum.GetValues(typeof(Placement)).Cast<Placement>())
                        foreach (var size in new[] { 2, 10 })
                            foreach (var preserve in new[] { false, true })
                                foreach (var lru in new[] { false, true })
                                    foreach (var warm in new[] { false, true })
                                    {
                                        Mapper.PreserveReferences = preserve;
                                        Mapper.UseLruCache = lru;
                                        var (source, sourceType, destType, free) = Place(form, placement, size);
                                        foreach (var (door, map) in DoorsFor(source, sourceType, destType))
                                        {
                                            cases++;
                                            var name = $"{form.Name} as {placement} size {size} through {door} preserve={preserve} lru={lru} warm={warm}";
                                            var slack = free + Slack;
                                            if (!warm) Mapper.ClearCache();
                                            Built = 0;
                                            var result = map(MapperFactory.Create(new MapperOptions { PreserveReferences = preserve }));
                                            var built = Built;
                                            var over = built + Unbuilt(result) + slack;

                                            IMapperInstance Factory(int limit)
                                            {
                                                var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit, PreserveReferences = preserve });
                                                if (!warm) return factory;
                                                var saved = Built;
                                                Stops(() => map(factory));
                                                Built = saved;
                                                return factory;
                                            }

                                            if (!warm) Mapper.ClearCache();
                                            if (Stops(map, Factory(over), over))
                                            {
                                                failures.Add($"{name}: built {built}, stopped at {over}, so something was counted twice");
                                                continue;
                                            }

                                            if (built <= slack + 1) continue;
                                            if (!warm) Mapper.ClearCache();
                                            var under = built - slack - 1;
                                            if (!Stops(map, Factory(under), under))
                                            {
                                                failures.Add($"{name}: built {built}, not stopped at {under}");
                                                continue;
                                            }

                                            if (!warm) Mapper.ClearCache();
                                            var third = Math.Max(1, (built - free) / 3);
                                            var limited = Factory(third);
                                            Built = 0;
                                            var stopped = Stops(map, limited, third);
                                            if (!stopped || Built > third + slack) failures.Add($"{name}: built {Built} under a limit of {third}, stopped={stopped}");
                                        }
                                    }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 3_000, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(2000)));
        }

        /// <summary>A warm factory with the limit: its caches filled by a map under the default first.</summary>
        private static IMapperInstance Limited(int limit, bool preserve, Kind kind)
        {
            var factory = MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit, PreserveReferences = preserve });
            var saved = Built;
            try
            {
                factory.MapTo<DfRootDto>(Shape(kind, 1));
            }
            catch (Exception e) when (Mapper.FindLimit(e, 0) != null)
            {
            }

            Built = saved;
            return factory;
        }
    }
}
