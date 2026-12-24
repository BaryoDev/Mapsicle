using System.Threading;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// The fluent lane throws on a deep acyclic chain before the end of the stack, like the static one.
    /// </summary>
    /// <remarks>
    /// A 2,200 deep chain overflowed a default thread through the fluent mapper. On regression this
    /// file aborts the test host rather than failing an assertion.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class FluentStackHeadroomTests
    {
        public class FshNode { public int Value { get; set; } public FshNode? Next { get; set; } }
        public class FshNodeDto { public int Value { get; set; } public FshNodeDto? Next { get; set; } }

        private static (int Length, Exception? Thrown) Map(int chainLength)
        {
            FshNode? head = null;
            for (var i = chainLength - 1; i >= 0; i--) head = new FshNode { Value = i, Next = head };

            var mapper = new MapperConfiguration(_ => { }).CreateMapper();
            var length = 0;
            Exception? thrown = null;
            var thread = new Thread(() => thrown = Record.Exception(() =>
            {
                for (var at = mapper.Map<FshNodeDto>(head); at != null; at = at.Next) length++;
            }), 1024 * 1024);
            thread.Start();
            thread.Join();
            return (length, thrown);
        }

        [Fact]
        public void AChainDeeperThanTheStackThrowsInsteadOfOverflowing()
        {
            var (length, thrown) = Map(20_000);

            Assert.StartsWith("[Mapsicle] The graph is too deep", Assert.IsAssignableFrom<InvalidOperationException>(thrown).Message);
            Assert.Equal(0, length);
        }

        [Fact]
        public void AChainTheStackCanHoldStillMapsWhole() =>
            Assert.Equal((500, null), Map(500));
    }
}
