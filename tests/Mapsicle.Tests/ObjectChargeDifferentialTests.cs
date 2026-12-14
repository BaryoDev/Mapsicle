using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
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

        private static void Map(DfDoor door, DfRoot root, int? limit, bool preserve, IMapperInstance? factory)
        {
            factory ??= MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = limit ?? Mapper.DefaultMaxObjectsPerCall, PreserveReferences = preserve });
            var saved = Mapper.MaxObjectsPerCall;
            if (limit is int l) Mapper.MaxObjectsPerCall = l;
            try
            {
                switch (door)
                {
                    case DfDoor.CoreUntyped: Mapper.MapTo<DfRootDto>(root); break;
                    case DfDoor.CoreTyped: root.MapTo<DfRoot, DfRootDto>(); break;
                    case DfDoor.CoreOnto: root.Map(new DfRootDto()); break;
                    case DfDoor.CoreList: ((IEnumerable)new List<DfRoot> { root, root }).MapTo<DfRootDto>(); break;
                    case DfDoor.CoreTypedList: new List<DfRoot> { root, root }.MapTo<DfRoot, DfRootDto>(); break;
                    case DfDoor.FactoryUntyped: factory.MapTo<DfRootDto>(root); break;
                    case DfDoor.FactoryOnto: factory.Map(root, new DfRootDto()); break;
                    case DfDoor.FactoryList: factory.MapTo<DfRootDto>((IEnumerable)new List<DfRoot> { root, root }); break;
                }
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
                                        Map(door, root, null, preserve, factory);
                                        var built = Built;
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
            Assert.True(failures.Count == 0, $"{failures.Count} of {cases} cases:\n" + string.Join("\n", failures.Take(40)));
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
