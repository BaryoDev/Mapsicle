using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle.NamingConventions;
using Xunit;

namespace Mapsicle.NamingConventions.Tests
{
    public class NcLimitNode { public string Name { get; set; } = ""; public List<NcLimitNode> Links { get; set; } = new(); }

    public class NcLimitNodeDto { public string Name { get; set; } = ""; public List<NcLimitNodeDto> Links { get; set; } = new(); }

    /// <summary>A snake_case source whose getter maps a dense graph when read.</summary>
    public class NcLimitSource
    {
        public static NcLimitNode? Dense;

        public string dense_name => Mapper.MapTo<NcLimitNodeDto>(Dense)!.Name;
    }

    public class NcLimitDest { public string DenseName { get; set; } = ""; }

    /// <summary>
    /// The convention mapper reads members by reflection and skips one that throws. The limit
    /// comes back wrapped in a TargetInvocationException there, and must still reach the caller.
    /// </summary>
    [Collection("StaticMapperTests")]
    public class ConventionObjectLimitTests
    {
        private static NcLimitNode Complete(int n)
        {
            var nodes = Enumerable.Range(0, n).Select(i => new NcLimitNode { Name = "n" + i }).ToArray();
            foreach (var from in nodes)
            {
                foreach (var to in nodes)
                {
                    if (from != to) from.Links.Add(to);
                }
            }

            return nodes[0];
        }

        [Fact]
        public void TheLimitReachedInsideAReflectedGetterReachesTheCaller()
        {
            var saved = Mapper.MaxObjectsPerCall;
            Mapper.MaxObjectsPerCall = 20_000;
            NcLimitSource.Dense = Complete(12);
            try
            {
                var thrown = Assert.ThrowsAny<InvalidOperationException>(() =>
                    new NcLimitSource().MapWithConvention<NcLimitSource, NcLimitDest>(NamingConvention.SnakeCase, NamingConvention.PascalCase));

                Assert.Contains("MaxObjectsPerCall", thrown.Message);

                // The next call on the thread starts clean.
                NcLimitSource.Dense = Complete(4);
                var dest = new NcLimitSource().MapWithConvention<NcLimitSource, NcLimitDest>(NamingConvention.SnakeCase, NamingConvention.PascalCase);
                Assert.Equal("n0", dest!.DenseName);
            }
            finally
            {
                Mapper.MaxObjectsPerCall = saved;
                NcLimitSource.Dense = null;
            }
        }

        // Skipped as a member that cannot be read, it left DenseName empty and said nothing.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGraphTooDeepForTheStackReachesTheCaller(bool fluent)
        {
            var mapper = new Mapsicle.Fluent.MapperConfiguration(c => c.CreateMap<NcLimitSource, NcLimitDest>()).CreateMapper();
            NcLimitDest? dest = null;
            Exception? Map(int depth)
            {
                NcLimitSource.Dense = new NcLimitNode { Name = "end" };
                for (var i = 1; i < depth; i++) NcLimitSource.Dense = new NcLimitNode { Name = "n" + i, Links = { NcLimitSource.Dense } };

                Exception? thrown = null;
                var thread = new Thread(() => thrown = Record.Exception(() =>
                {
                    dest = fluent
                        ? mapper.MapWithConvention<NcLimitSource, NcLimitDest>(new NcLimitSource(), NamingConvention.SnakeCase, NamingConvention.PascalCase)
                        : new NcLimitSource().MapWithConvention<NcLimitSource, NcLimitDest>(NamingConvention.SnakeCase, NamingConvention.PascalCase);
                }), 1024 * 1024);
                thread.Start();
                thread.Join();
                return thrown;
            }

            try
            {
                var thrown = Assert.IsAssignableFrom<InvalidOperationException>(Map(30_000));
                Assert.StartsWith("[Mapsicle] The graph is too deep", thrown.Message);
                Assert.Null(dest);

                Assert.Null(Map(200));
                Assert.Equal("n199", dest!.DenseName);
            }
            finally
            {
                NcLimitSource.Dense = null;
            }
        }
    }
}
