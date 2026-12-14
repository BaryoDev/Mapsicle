using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle.Fluent;
using Mapsicle.NamingConventions;
using Xunit;

namespace Mapsicle.NamingConventions.Tests
{
    /// <summary>Turns a static setting on, so nothing else in the assembly runs beside it.</summary>
    [CollectionDefinition("PreserveReferencesSetting", DisableParallelization = true)]
    public class PreserveReferencesSettingCollection
    {
    }

    /// <summary>
    /// A door built on <see cref="IMapper"/> does not read <see cref="Mapper.PreserveReferences"/>:
    /// a map a getter starts under it follows the rule with the setting off.
    /// </summary>
    [Collection("PreserveReferencesSetting")]
    public class PreserveReferencesDoorTests : IDisposable
    {
        private const int NineNodeCopies = 109_601;
        private readonly bool _saved = Mapper.PreserveReferences;

        public PreserveReferencesDoorTests() => Mapper.PreserveReferences = true;

        public void Dispose()
        {
            Mapper.PreserveReferences = _saved;
            PrSource.Dense = null;
        }

        private static PrNode Complete(int n)
        {
            var nodes = Enumerable.Range(0, n).Select(i => new PrNode { Name = "n" + i }).ToArray();
            foreach (var from in nodes)
            {
                foreach (var to in nodes)
                {
                    if (from != to) from.Links.Add(to);
                }
            }

            return nodes[0];
        }

        public class PrNode { public string Name { get; set; } = ""; public List<PrNode> Links { get; set; } = new(); }

        public class PrNodeDto
        {
            public static int Built;
            public PrNodeDto() { System.Threading.Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public List<PrNodeDto> Links { get; set; } = new();
        }

        /// <summary>A snake_case source whose getter maps a dense graph when read.</summary>
        public class PrSource
        {
            public static PrNode? Dense;

            public string dense_name => Mapper.MapTo<PrNodeDto>(Dense)!.Name;
        }

        public class PrDest { public string DenseName { get; set; } = ""; }

        [Fact]
        public void MapWithConventionWithAMapperDoesNotReadTheSetting()
        {
            // The setting is on: a core map on its own builds each of the nine nodes once.
            PrNodeDto.Built = 0;
            Assert.NotNull(Mapper.MapTo<PrNodeDto>(Complete(9)));
            Assert.Equal(9, PrNodeDto.Built);

            PrSource.Dense = Complete(9);
            PrNodeDto.Built = 0;

            var dest = new MapperConfiguration(c => c.CreateMap<PrSource, PrDest>()).CreateMapper().MapWithConvention<PrSource, PrDest>(new PrSource(), NamingConvention.SnakeCase, NamingConvention.PascalCase);
            Assert.Equal("n0", dest!.DenseName);

            Assert.Equal(NineNodeCopies, PrNodeDto.Built);
        }
    }
}
