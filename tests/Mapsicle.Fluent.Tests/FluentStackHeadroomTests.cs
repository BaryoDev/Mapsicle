using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    // On regression a stack overflow aborts the test host rather than failing an assertion.
    [Collection("StaticMapperTests")]
    public class FluentStackHeadroomTests
    {
        public class FshNode { public FshNode? Next { get; set; } public List<FshNode>? Kids { get; set; } }
        public class FshNodeDto { public FshNodeDto? Next { get; set; } public List<FshNodeDto>? Kids { get; set; } }

        private static FshNode Chain(int length, bool lists)
        {
            var head = new FshNode();
            for (var i = 1; i < length; i++) head = lists ? new FshNode { Kids = new() { head } } : new FshNode { Next = head };
            return head;
        }

        private static int MappedDepth(int length, bool lists)
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<FshNode, FshNodeDto>()).CreateMapper();
            var source = Chain(length, lists);
            var before = Mapper.MaxDepth;
            Mapper.MaxDepth = 1_000_000;
            try
            {
                var depth = 0;
                var thread = new Thread(() =>
                {
                    for (var at = mapper.Map<FshNodeDto>(source); at != null; at = at.Next ?? (at.Kids is { Count: > 0 } ? at.Kids[0] : null)) depth++;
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
