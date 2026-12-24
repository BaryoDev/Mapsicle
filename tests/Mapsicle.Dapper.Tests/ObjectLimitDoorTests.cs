using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Mapsicle.Dapper;
using Mapsicle.Fluent;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Mapsicle.Dapper.Tests
{
    public class OlNode { public string Name { get; set; } = ""; public List<OlNode> Links { get; set; } = new(); }

    public class OlNodeDto
    {
        public static int Built;
        public OlNodeDto() { Interlocked.Increment(ref Built); }
        public string Name { get; set; } = "";
        public List<OlNodeDto> Links { get; set; } = new();
    }

    /// <summary>A source whose getter maps a graph: what any door here maps on its way.</summary>
    public class OlHook
    {
        public static OlNode? Graph;

        public int Id { get; set; } = 1;

        public string Dense => Mapper.MapTo<OlNodeDto>(Graph)!.Name;
    }

    public class OlHookDto { public int Id { get; set; } public string Dense { get; set; } = ""; }

    /// <summary>
    /// Every door of this package opens one call for the limit on objects per call: a single map
    /// stops at the limit, and the items of a collection share one count.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class ObjectLimitDoorTests
    {
        private const int NineNodeCopies = 109_601;

        private static OlNode Complete(int n)
        {
            var nodes = Enumerable.Range(0, n).Select(i => new OlNode { Name = "n" + i }).ToArray();
            foreach (var from in nodes)
            {
                foreach (var to in nodes)
                {
                    if (from != to) from.Links.Add(to);
                }
            }

            return nodes[0];
        }

        private static void StopsAt(int limit, OlNode graph, Func<object?> door)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = limit;
            OlHook.Graph = graph;
            OlNodeDto.Built = 0;
            try
            {
                var thrown = Assert.ThrowsAny<Exception>(() => door());
                while (thrown is AggregateException aggregate) thrown = aggregate.InnerExceptions[0];
                Assert.IsAssignableFrom<InvalidOperationException>(thrown);
                Assert.Contains("MaxObjectsPerCall", thrown.Message);
                // Each copy costs one, and so does each link refused as a repeat. Every link builds a
                // copy or is refused, so a copy costs about as many units as a node has links.
                var perNode = graph.Links.Count;
                Assert.InRange(OlNodeDto.Built, limit / perNode - 20, limit / perNode + 20);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
                OlHook.Graph = null;
            }
        }

        private static OlHook[] Three() => new[] { new OlHook { Id = 1 }, new OlHook { Id = 2 }, new OlHook { Id = 3 } };

        private const string ThreeRows = "select 1 as Id union all select 2 union all select 3";

        private static SqliteConnection Db()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            connection.Open();
            return connection;
        }

        public static IEnumerable<object[]> SingleDoors() => new[] { "QueryAndMap", "QueryAndMap config", "QueryAndMap mapper", "QueryAndMapAsync", "QueryAndMapAsync mapper", "QuerySingleAndMap", "QuerySingleAndMap mapper", "QueryFirstAndMap", "QuerySingleAndMapAsync", "QuerySingleAndMapAsync mapper", "QueryFirstAndMapAsync" }.Select(name => new object[] { name });

        public static IEnumerable<object[]> CollectionDoors() => new[] { "MapTo", "MapTo mapper", "QueryAndMap", "QueryAndMap mapper", "QueryAndMapAsync" }.Select(name => new object[] { name });

        [Theory]
        [MemberData(nameof(SingleDoors))]
        public void ASingleMapStopsAtTheLimit(string door)
        {
            // Twelve nodes that each link the others: far more paths than the limit.
            StopsAt(20_000, Complete(12), () => Single(door));
        }

        [Theory]
        [MemberData(nameof(CollectionDoors))]
        public void TheItemsOfOneCallShareOneCount(string door)
        {
            // Each item maps nine nodes, which fits the limit alone; three of them do not.
            StopsAt(250_000, Complete(9), () => Collection(door));
        }

        private static OlNode Chain(int length)
        {
            var head = new OlNode { Name = "end" };
            for (var i = 1; i < length; i++)
            {
                var next = new OlNode { Name = "n" + i };
                next.Links.Add(head);
                head = next;
            }

            return head;
        }

        private static Exception? OnAOneMegabyteThread(Func<object?> door)
        {
            Exception? thrown = null;
            var thread = new Thread(() => thrown = Record.Exception(() => { door(); }), 1024 * 1024);
            thread.Start();
            thread.Join();
            while (thrown is AggregateException aggregate) thrown = aggregate.InnerExceptions[0];
            return thrown;
        }

        public static IEnumerable<object[]> EveryDoor() => SingleDoors().Concat(CollectionDoors()).GroupBy(door => door[0]).Select(same => same.First());

        // It came back cut short, and the package went on to write, cache or validate that.
        [Theory]
        [MemberData(nameof(EveryDoor))]
        public void AGraphTooDeepForTheStackThrowsThroughEachDoor(string door)
        {
            try
            {
                OlHook.Graph = Chain(30_000);
                var thrown = OnAOneMegabyteThread(() => Open(door));
                Assert.IsAssignableFrom<InvalidOperationException>(thrown);
                Assert.StartsWith("[Mapsicle] The graph is too deep", thrown!.Message);

                OlHook.Graph = Chain(200);
                Assert.Null(OnAOneMegabyteThread(() => Open(door)));
            }
            finally
            {
                OlHook.Graph = null;
            }
        }

        private object? Open(string door) => SingleDoors().Any(name => (string)name[0] == door) ? Single(door) : Collection(door);

        private object? Single(string door)
        {
            switch (door)
            {
                case "QueryAndMap": return Db().QueryAndMap<OlHook, OlHookDto>("select 1 as Id");
                case "QueryAndMap config": return Db().QueryAndMap<OlHook, OlHookDto>("select 1 as Id", new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()));
                case "QueryAndMap mapper": return Db().QueryAndMap<OlHook, OlHookDto>("select 1 as Id", new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper());
                case "QueryAndMapAsync": return Db().QueryAndMapAsync<OlHook, OlHookDto>("select 1 as Id").GetAwaiter().GetResult();
                case "QueryAndMapAsync mapper": return Db().QueryAndMapAsync<OlHook, OlHookDto>("select 1 as Id", new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper()).GetAwaiter().GetResult();
                case "QuerySingleAndMap": return Db().QuerySingleAndMap<OlHook, OlHookDto>("select 1 as Id");
                case "QuerySingleAndMap mapper": return Db().QuerySingleAndMap<OlHook, OlHookDto>("select 1 as Id", new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper());
                case "QueryFirstAndMap": return Db().QueryFirstAndMap<OlHook, OlHookDto>("select 1 as Id");
                case "QuerySingleAndMapAsync": return Db().QuerySingleAndMapAsync<OlHook, OlHookDto>("select 1 as Id").GetAwaiter().GetResult();
                case "QuerySingleAndMapAsync mapper": return Db().QuerySingleAndMapAsync<OlHook, OlHookDto>("select 1 as Id", new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper()).GetAwaiter().GetResult();
                case "QueryFirstAndMapAsync": return Db().QueryFirstAndMapAsync<OlHook, OlHookDto>("select 1 as Id").GetAwaiter().GetResult();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        private object? Collection(string door)
        {
            switch (door)
            {
                case "MapTo": return DapperExtensions.MapTo<OlHookDto>(Three().Cast<object>());
                case "MapTo mapper": return DapperExtensions.MapTo<OlHook, OlHookDto>(Three(), new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper());
                case "QueryAndMap": return Db().QueryAndMap<OlHook, OlHookDto>(ThreeRows);
                case "QueryAndMap mapper": return Db().QueryAndMap<OlHook, OlHookDto>(ThreeRows, new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper());
                case "QueryAndMapAsync": return Db().QueryAndMapAsync<OlHook, OlHookDto>(ThreeRows).GetAwaiter().GetResult();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }
    }
}
