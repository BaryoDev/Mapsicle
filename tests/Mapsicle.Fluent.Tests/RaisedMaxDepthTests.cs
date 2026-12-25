using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    // MaxDepth is global, and other classes here read it while they run.
    [CollectionDefinition("RaisedMaxDepthTests", DisableParallelization = true)]
    public class RaisedMaxDepthCollection { }

    // On regression a stack overflow aborts the test host rather than failing an assertion.
    [Collection("RaisedMaxDepthTests")]
    public class RaisedMaxDepthTests
    {
        public class RmdNode { public RmdNode? Next { get; set; } public List<RmdNode>? Kids { get; set; } }
        public class RmdNodeDto { public RmdNodeDto? Next { get; set; } public List<RmdNodeDto>? Kids { get; set; } }

        private static RmdNode Chain(int length, bool lists)
        {
            var head = new RmdNode();
            for (var i = 1; i < length; i++) head = lists ? new RmdNode { Kids = new() { head } } : new RmdNode { Next = head };
            return head;
        }

        // A pair mapped into its own type takes a different depth check from any other pair.
        [Fact]
        public void ARaisedMaxDepthStillStopsATypeMappedIntoItself()
        {
            Assert.InRange(CopiedDepth(20_000), 33, 19_999);
            Assert.Equal(200, CopiedDepth(200));
        }

        private static int CopiedDepth(int length)
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<RmdNode, RmdNode>()).CreateMapper();
            var source = Chain(length, lists: false);
            var before = Mapper.MaxDepth;
            Mapper.MaxDepth = 1_000_000;
            try
            {
                var depth = 0;
                var thread = new Thread(() =>
                {
                    for (var at = mapper.Map<RmdNode>(source); at != null; at = at.Next) depth++;
                }, 1024 * 1024);
                thread.Start();
                thread.Join();
                return depth;
            }
            finally
            {
                Mapper.MaxDepth = before;
            }
        }

        private static int MappedDepth(int length, bool lists)
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<RmdNode, RmdNodeDto>()).CreateMapper();
            var source = Chain(length, lists);
            var before = Mapper.MaxDepth;
            Mapper.MaxDepth = 1_000_000;
            try
            {
                var depth = 0;
                var thread = new Thread(() =>
                {
                    for (var at = mapper.Map<RmdNodeDto>(source); at != null; at = at.Next ?? (at.Kids is { Count: > 0 } ? at.Kids[0] : null)) depth++;
                }, 1024 * 1024);
                thread.Start();
                thread.Join();
                return depth;
            }
            finally
            {
                Mapper.MaxDepth = before;
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARaisedMaxDepthStillStopsBeforeTheStackRunsOut(bool lists) =>
            Assert.InRange(MappedDepth(20_000, lists), 33, 19_999);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARaisedMaxDepthStillMapsAChainTheStackCanHold(bool lists) =>
            Assert.Equal(200, MappedDepth(200, lists));
    }
}
