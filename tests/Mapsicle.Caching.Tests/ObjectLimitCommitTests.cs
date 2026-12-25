using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapsicle.Caching;
using Mapsicle.Fluent;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Xunit;

namespace Mapsicle.Caching.Tests
{
    /// <summary>A source whose getter maps a graph and swallows whatever that throws.</summary>
    public class OlSwallow
    {
        public int Id { get; set; } = 1;

        public string Dense
        {
            get
            {
                try
                {
                    return Mapper.MapTo<OlNodeDto>(OlHook.Graph)!.Name;
                }
                catch (InvalidOperationException)
                {
                    return "swallowed";
                }
            }
        }
    }

    /// <summary>A source whose getter runs a door, so the door runs inside a larger call.</summary>
    public class OlOuter
    {
        public static Action? Door;

        public string Inner
        {
            get
            {
                Door!();
                return "";
            }
        }
    }

    public class OlOuterDto { public string Inner { get; set; } = ""; }

    /// <summary>
    /// A door that writes a mapped value somewhere that outlives the call writes nothing when the
    /// call reached the limit on objects per call, even when a getter swallowed the limit and the
    /// door runs inside a larger call that only throws on its way out.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class ObjectLimitCommitTests
    {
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

        private static void Trips(Action door, bool inside)
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = 20_000;
            OlHook.Graph = Complete(12);
            OlOuter.Door = door;
            try
            {
                var thrown = Assert.ThrowsAny<Exception>(() =>
                {
                    if (inside) Mapper.MapTo<OlOuterDto>(new OlOuter());
                    else door();
                });
                while (thrown is AggregateException aggregate) thrown = aggregate.InnerExceptions[0];
                Assert.Contains("MaxObjectsPerCall", thrown.Message);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
                OlHook.Graph = null;
                OlOuter.Door = null;
            }
        }

        public static IEnumerable<object[]> Places() =>
            new[] { "MapToCached", "MapToCached mapper", "MapToCachedAuto", "CachedMapper", "MapCollectionToCached", "MapToCachedAsync", "MapToCachedAsync mapper" }
                .SelectMany(door => new[] { new object[] { door, true }, new object[] { door, false } });

        [Theory]
        [MemberData(nameof(Places))]
        public void ACacheHoldsNothingAfterTheLimit(string door, bool inside)
        {
            var memory = new MemoryCache(new MemoryCacheOptions());
            var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

            Trips(() =>
            {
                switch (door)
                {
                    case "MapToCached": new OlSwallow().MapToCached<OlHookDto>(memory, "k"); break;
                    case "MapToCached mapper": new MapperConfiguration(c => c.CreateMap<OlSwallow, OlHookDto>()).CreateMapper().MapToCached<OlHookDto>(new OlSwallow(), memory, "k"); break;
                    case "MapToCachedAuto": new OlSwallow().MapToCachedAuto<OlHookDto>(memory); break;
                    case "CachedMapper": new CachedMapper(new MapperConfiguration(c => c.CreateMap<OlSwallow, OlHookDto>()).CreateMapper(), memory).Map<OlHookDto>(new OlSwallow()); break;
                    case "MapCollectionToCached": new object[] { new OlSwallow() }.MapCollectionToCached<OlHookDto>(memory, _ => "k"); break;
                    case "MapToCachedAsync": new OlSwallow().MapToCachedAsync<OlHookDto>(distributed, "k").GetAwaiter().GetResult(); break;
                    case "MapToCachedAsync mapper": new MapperConfiguration(c => c.CreateMap<OlSwallow, OlHookDto>()).CreateMapper().MapToCachedAsync<OlHookDto>(new OlSwallow(), distributed, "k").GetAwaiter().GetResult(); break;
                    default: throw new ArgumentOutOfRangeException(nameof(door));
                }
            }, inside);

            Assert.Equal(0, memory.Count);
            Assert.Null(distributed.Get("k"));
        }

        [Fact]
        public void ACacheHoldsNothingAfterAFactoryLimitSwallowedInsideTheCall()
        {
            var memory = new MemoryCache(new MemoryCacheOptions());

            Trips(() => new OlFactorySwallow().MapToCached<OlHookDto>(memory, "k"), inside: true);

            Assert.Equal(0, memory.Count);
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(true, false)]
        public void ACacheHoldsNothingAfterALimitReachedWhileTheValueIsSerialized(bool fluent, bool inside)
        {
            var distributed = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

            Trips(() =>
            {
                if (fluent)
                {
                    new MapperConfiguration(c => c.CreateMap<OlPlain, OlSerializedDto>()).CreateMapper()
                        .MapToCachedAsync<OlSerializedDto>(new OlPlain(), distributed, "k").GetAwaiter().GetResult();
                }
                else
                {
                    new OlPlain().MapToCachedAsync<OlSerializedDto>(distributed, "k").GetAwaiter().GetResult();
                }
            }, inside);

            Assert.Null(distributed.Get("k"));
        }
    }

    /// <summary>A source whose getter runs a factory map over the limit and swallows it.</summary>
    public class OlFactorySwallow
    {
        public int Id { get; set; } = 1;

        public string Dense
        {
            get
            {
                try
                {
                    return MapperFactory.Create(new MapperOptions { MaxObjectsPerCall = 1_000 }).MapTo<OlNodeDto>(OlHook.Graph)!.Name;
                }
                catch (InvalidOperationException)
                {
                    return "swallowed";
                }
            }
        }
    }

    public class OlPlain { public string Name { get; set; } = "a"; }

    /// <summary>A destination whose getter, read when it is serialized, maps a graph and swallows the limit.</summary>
    public class OlSerializedDto
    {
        public string Name { get; set; } = "";

        public string Dense
        {
            get
            {
                try
                {
                    return Mapper.MapTo<OlNodeDto>(OlHook.Graph)!.Name;
                }
                catch (InvalidOperationException)
                {
                    return "swallowed";
                }
            }
        }
    }
}
