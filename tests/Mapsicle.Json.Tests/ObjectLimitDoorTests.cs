using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mapsicle.Fluent;
using Mapsicle.Json;
using Xunit;

namespace Mapsicle.Json.Tests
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

        private static object? Run(Func<Task> task)
        {
            task().GetAwaiter().GetResult();
            return null;
        }

        public static IEnumerable<object[]> SingleDoors() => new[] { "MapToJson", "MapToJson mapper", "MapToJsonBytes", "MapToJsonAsync", "MapFromJson", "MapFromJson mapper", "MapFromJsonAsync", "MapFromJsonBytes" }.Select(name => new object[] { name });

        public static IEnumerable<object[]> CollectionDoors() => new[] { "MapCollectionToJson", "MapCollectionFromJson" }.Select(name => new object[] { name });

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

        private object? Single(string door)
        {
            switch (door)
            {
                case "MapToJson": return new OlHook().MapToJson<OlHookDto>();
                case "MapToJson mapper": return new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper().MapToJson<OlHookDto>(new OlHook());
                case "MapToJsonBytes": return new OlHook().MapToJsonBytes<OlHookDto>();
                case "MapToJsonAsync": return Run(() => new OlHook().MapToJsonAsync<OlHookDto>(new MemoryStream()));
                case "MapFromJson": return "{\"Id\":1}".MapFromJson<OlHook, OlHookDto>();
                case "MapFromJson mapper": return new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper().MapFromJson<OlHook, OlHookDto>("{\"Id\":1}");
                case "MapFromJsonAsync": return new MemoryStream(Encoding.UTF8.GetBytes("{\"Id\":1}")).MapFromJsonAsync<OlHook, OlHookDto>().GetAwaiter().GetResult();
                case "MapFromJsonBytes": return JsonMappingExtensions.MapFromJsonBytes<OlHook, OlHookDto>(Encoding.UTF8.GetBytes("{\"Id\":1}"));
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }

        private object? Collection(string door)
        {
            switch (door)
            {
                case "MapCollectionToJson": return Three().Cast<object>().MapCollectionToJson<OlHookDto>();
                case "MapCollectionFromJson": return "[{\"Id\":1},{\"Id\":2},{\"Id\":3}]".MapCollectionFromJson<OlHook, OlHookDto>();
                default: throw new ArgumentOutOfRangeException(nameof(door));
            }
        }
    }
}
