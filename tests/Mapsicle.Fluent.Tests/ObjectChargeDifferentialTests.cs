using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>Switches static settings, so nothing else in the assembly runs beside it.</summary>
    [CollectionDefinition("ObjectChargeDifferential", DisableParallelization = true)]
    public class ObjectChargeDifferentialCollection
    {
    }

    /// <summary>
    /// The fluent mapper, configured for the root only or for every pair. Every destination object a call builds is counted against <see cref="Mapper.MaxObjectsPerCall"/>.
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

        public enum DfDoor { Untyped, Typed, Onto, List }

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

        private static IMapper Configured(bool everyPair) => new MapperConfiguration(c =>
        {
            c.CreateMap<DfRoot, DfRootDto>();
            if (!everyPair) return;
            c.CreateMap<DfLeaf, DfLeafDto>();
            c.CreateMap<DfNode, DfNodeDto>();
            c.CreateMap<DfL0, DfL0Dto>();
            c.CreateMap<DfL1, DfL1Dto>();
            c.CreateMap<DfL2, DfL2Dto>();
            c.CreateMap<DfL3, DfL3Dto>();
        }).CreateMapper();

        private static object? Map(DfDoor door, DfRoot root, int? limit, IMapper mapper)
        {
            var saved = Mapper.MaxObjectsPerCall;
            if (limit is int l) Mapper.MaxObjectsPerCall = l;
            try
            {
                switch (door)
                {
                    case DfDoor.Untyped: return mapper.Map<DfRootDto>(root);
                    case DfDoor.Typed: return mapper.Map<DfRoot, DfRootDto>(root);
                    case DfDoor.Onto: return mapper.Map(root, new DfRootDto());
                    case DfDoor.List: return mapper.Map<List<DfRootDto>>(new List<DfRoot> { root, root });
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
            catch (Exception e) when (IsLimit(e))
            {
                return true;
            }
        }

        private static bool IsLimit(Exception? e)
        {
            for (var depth = 0; e != null && depth < 16; depth++, e = e.InnerException)
            {
                if (e is AggregateException aggregate) e = aggregate.InnerExceptions[0];
                if (e is InvalidOperationException && e.Message.Contains("MaxObjectsPerCall")) return true;
            }

            return false;
        }

        public class DfHold<T> { public T? Value { get; set; } }
        public class DfHoldDto<T> : DfDto { public T? Value { get; set; } }

        public class DfGen { public int X { get; set; } }
        public class DfGenDto : DfDto { public int X { get; set; } }
        public class DfGenNode { public List<DfGenNode> Kids { get; set; } = new(); }
        public class DfGenNodeDto : DfDto { public List<DfGenNodeDto> Kids { get; set; } = new(); }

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

        /// <summary>A shape: how to build its source, and its pair.</summary>
        private sealed record Form(string Name, Type Source, Type Destination, Func<int, object> Make);

        private static IEnumerable<Form> Forms()
        {
            static int N(int size) => size * 20;
            yield return new Form("leaves", typeof(List<DfLeaf>), typeof(List<DfLeafDto>), size => Leaves(N(size)));
            yield return new Form("array", typeof(DfLeaf[]), typeof(DfLeafDto[]), size => Leaves(N(size)).ToArray());
            yield return new Form("dictionary", typeof(Dictionary<int, DfLeaf>), typeof(Dictionary<int, DfLeafDto>), size => Leaves(N(size)).ToDictionary(l => l.X));
            yield return new Form("boxes", typeof(List<DfBox>), typeof(List<DfBoxDto>), size => Leaves(N(size)).Select(l => new DfBox { Leaf = l }).ToList());
            yield return new Form("constructed", typeof(List<DfLeaf>), typeof(List<DfCtorLeafDto>), size => Leaves(N(size)));
            yield return new Form("list of lists", typeof(List<List<DfLeaf>>), typeof(List<List<DfLeafDto>>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5)).ToList());
            yield return new Form("dictionary of lists", typeof(Dictionary<int, List<DfLeaf>>), typeof(Dictionary<int, List<DfLeafDto>>), size => Enumerable.Range(0, size * 4).ToDictionary(i => i, _ => Leaves(5)));
            yield return new Form("list of arrays", typeof(List<DfLeaf[]>), typeof(List<DfLeafDto[]>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5).ToArray()).ToList());
            yield return new Form("list of dictionaries", typeof(List<Dictionary<int, DfLeaf>>), typeof(List<Dictionary<int, DfLeafDto>>), size => Enumerable.Range(0, size * 4).Select(_ => Leaves(5).ToDictionary(l => l.X)).ToList());
            yield return new Form("graph", typeof(DfNode), typeof(DfNodeDto), size => Shape(Kind.Graph, size).Graph!);
            yield return new Form("ladder", typeof(DfL0), typeof(DfL0Dto), size => Shape(Kind.Ladder, size).Ladder!);
            yield return new Form("generated", typeof(List<DfGen>), typeof(List<DfGenDto>), size => Enumerable.Range(0, N(size)).Select(i => new DfGen { X = i }).ToList());
            yield return new Form("generated tree", typeof(DfGenNode), typeof(DfGenNodeDto), size => GenTree(size < 5 ? 3 : 5));
        }

        public enum Placement { Root, Member, ListItem, DictionaryValue }

        private static MethodInfo Find(string name, int arity, int parameters) =>
            typeof(IMapper).GetMethods().Single(m => m.Name == name && m.GetGenericArguments().Length == arity && m.GetParameters().Length == parameters);

        private static readonly MethodInfo UntypedMap = Find("Map", 1, 1);
        private static readonly MethodInfo TypedMap = Find("Map", 2, 1);
        private static readonly MethodInfo OntoMap = Find("Map", 2, 2);

        /// <summary>A shape placed as the root, a member of a holder, a list item or a dictionary value.</summary>
        private static (object Source, Type SourceType, Type DestType) Place(Form form, Placement placement, int size)
        {
            switch (placement)
            {
                case Placement.Root:
                    return (form.Make(size), form.Source, form.Destination);
                case Placement.Member:
                    var holder = Activator.CreateInstance(typeof(DfHold<>).MakeGenericType(form.Source))!;
                    holder.GetType().GetProperty("Value")!.SetValue(holder, form.Make(size));
                    return (holder, holder.GetType(), typeof(DfHoldDto<>).MakeGenericType(form.Destination));
                case Placement.ListItem:
                    var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(form.Source))!;
                    list.Add(form.Make(size));
                    list.Add(form.Make(size));
                    return (list, list.GetType(), typeof(List<>).MakeGenericType(form.Destination));
                default:
                    var dictionary = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(int), form.Source))!;
                    dictionary.Add(0, form.Make(size));
                    dictionary.Add(1, form.Make(size));
                    return (dictionary, dictionary.GetType(), typeof(Dictionary<,>).MakeGenericType(typeof(int), form.Destination));
            }
        }

        private static IEnumerable<(string Door, Func<IMapper, object?> Map)> DoorsFor(object source, Type sourceType, Type destType)
        {
            yield return ("untyped", m => UntypedMap.MakeGenericMethod(destType).Invoke(m, new[] { source }));
            yield return ("typed", m => TypedMap.MakeGenericMethod(sourceType, destType).Invoke(m, new[] { source }));
            if (!typeof(IEnumerable).IsAssignableFrom(destType) && destType.GetConstructor(Type.EmptyTypes) != null)
            {
                yield return ("onto", m => OntoMap.MakeGenericMethod(sourceType, destType).Invoke(m, new[] { source, Activator.CreateInstance(destType) }));
            }
        }

        private static bool Stops(Func<IMapper, object?> map, IMapper mapper, int limit)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = limit;
            try
            {
                return Stops(() => map(mapper));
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

        /// <summary>Collections of scalars that each element has to be converted into.</summary>
        private static IEnumerable<Form> ConvertedForms(Pulled pulled)
        {
            yield return new Form("converted list", typeof(List<int>), typeof(List<long>), _ => Enumerable.Range(0, Scalars).ToList());
            yield return new Form("converted array", typeof(int[]), typeof(long[]), _ => Enumerable.Range(0, Scalars).ToArray());
            yield return new Form("converted set", typeof(HashSet<int>), typeof(HashSet<long>), _ => new HashSet<int>(Enumerable.Range(0, Scalars)));
            yield return new Form("converted dictionary", typeof(Dictionary<int, int>), typeof(Dictionary<int, long>), _ => Enumerable.Range(0, Scalars).ToDictionary(i => i));
            yield return new Form("lazy converted", typeof(IEnumerable<int>), typeof(List<long>), _ => LazyInts(pulled, Scalars));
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
                            foreach (var everyPair in new[] { false, true })
                            {
                                Mapper.PreserveReferences = preserve;
                                var (source, sourceType, destType) = Place(form, placement, 1);
                                var mapper = Configured(everyPair);
                                foreach (var (door, map) in DoorsFor(source, sourceType, destType))
                                {
                                    cases++;
                                    var name = $"{form.Name} as {placement} through {door} preserve={preserve} everyPair={everyPair}";
                                    Built = 0;
                                    var result = map(mapper);
                                    var over = Built + Unbuilt(result) + Slack;
                                    if (Stops(map, mapper, over)) failures.Add($"{name}: stopped at {over}, so something was counted twice");
                                    pulled.Count = 0;
                                    if (!Stops(map, mapper, limit)) failures.Add($"{name}: {Scalars} elements converted under a limit of {limit}");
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

            Assert.True(cases >= 100, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(2000)));
        }

        [Fact]
        public void TheItemsOfARootListAreCountedOnEveryListDoor()
        {
            var failures = new List<string>();
            const int limit = 1_000;
            foreach (var lazy in new[] { false, true })
                foreach (var everyPair in new[] { false, true })
                {
                    var pulled = new Pulled();
                    object source = lazy ? LazyLeaves(pulled, 200_000) : Leaves(3 * limit);
                    var sourceType = lazy ? typeof(IEnumerable<DfLeaf>) : typeof(List<DfLeaf>);
                    var mapper = Configured(everyPair);
                    foreach (var (door, map) in DoorsFor(source, sourceType, typeof(List<DfLeafDto>)))
                    {
                        var name = $"{(lazy ? "lazy" : "list")} root through {door} everyPair={everyPair}";
                        pulled.Count = 0;
                        if (!Stops(map, mapper, limit)) failures.Add($"{name}: not stopped at {limit}");
                        else if (pulled.Count > limit + Slack) failures.Add($"{name}: pulled {pulled.Count} under a limit of {limit}");
                    }
                }

            Assert.True(failures.Count == 0, string.Join("\n", failures));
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
                                    foreach (var everyPair in new[] { false, true })
                                    {
                                        Mapper.PreserveReferences = preserve;
                                        Mapper.UseLruCache = lru;
                                        var (source, sourceType, destType) = Place(form, placement, size);
                                        var mapper = Configured(everyPair);
                                        foreach (var (door, map) in DoorsFor(source, sourceType, destType))
                                        {
                                            cases++;
                                            var name = $"{form.Name} as {placement} size {size} through {door} preserve={preserve} lru={lru} everyPair={everyPair}";
                                            Built = 0;
                                            var result = map(mapper);
                                            var built = Built;
                                            var over = built + Unbuilt(result) + Slack;
                                            if (Stops(map, mapper, over))
                                            {
                                                failures.Add($"{name}: built {built}, stopped at {over}, so something was counted twice");
                                                continue;
                                            }

                                            if (built <= Slack + 1) continue;

                                            var under = built - Slack - 1;
                                            if (!Stops(map, mapper, under))
                                            {
                                                failures.Add($"{name}: built {built}, not stopped at {under}");
                                                continue;
                                            }

                                            var third = Math.Max(1, built / 3);
                                            Built = 0;
                                            var stopped = Stops(map, mapper, third);
                                            if (!stopped || Built > third + Slack) failures.Add($"{name}: built {Built} under a limit of {third}, stopped={stopped}");
                                        }
                                    }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 1_000, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(2000)));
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
                                foreach (var everyPair in new[] { false, true })
                                    foreach (var door in Enum.GetValues(typeof(DfDoor)).Cast<DfDoor>())
                                    {
                                        cases++;
                                        Mapper.PreserveReferences = preserve;
                                        Mapper.UseLruCache = lru;
                                        var root = Shape(kind, size);
                                        var mapper = Configured(everyPair);
                                        var name = $"{kind} size {size} {door} preserve={preserve} lru={lru} everyPair={everyPair}";

                                        Built = 0;
                                        var result = Map(door, root, null, mapper);
                                        var built = Built;
                                        var over = built + Unbuilt(result) + Slack;
                                        if (Stops(() => Map(door, root, over, mapper)))
                                        {
                                            failures.Add($"{name}: built {built}, stopped at {over}, so something was counted twice");
                                            continue;
                                        }

                                        if (built <= Slack + 1) continue;

                                        var under = built - Slack - 1;
                                        if (!Stops(() => Map(door, root, under, mapper)))
                                        {
                                            failures.Add($"{name}: built {built}, not stopped at {under}");
                                            continue;
                                        }

                                        var third = Math.Max(1, built / 3);
                                        Built = 0;
                                        var stopped = Stops(() => Map(door, root, third, mapper));
                                        if (!stopped || Built > third + Slack) failures.Add($"{name}: built {Built} under a limit of {third}, stopped={stopped}");
                                    }
            }
            finally
            {
                Mapper.PreserveReferences = savedPreserve;
                Mapper.UseLruCache = savedLru;
                Mapper.ClearCache();
            }

            Assert.True(cases >= 1_280, $"{cases} cases");
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(40)));
        }
    }
}
