using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mapsicle.Json;
using Xunit;

namespace Mapsicle.Json.Tests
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

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStreamGetsNothingAfterTheLimit(bool inside)
        {
            var stream = new MemoryStream();

            Trips(() => new OlSwallow().MapToJsonAsync<OlHookDto>(stream).GetAwaiter().GetResult(), inside);

            Assert.Equal(0, stream.Length);
        }
    }
}
