using System;
using System.Threading;
using Mapsicle.Fluent;
using Xunit;
using static Mapsicle.Fluent.Tests.GraphWorkBoundTests;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>The fluent mapper counts objects of types that never reach their own type too.</summary>
    [Collection("StaticMapperTests")]
    public class GraphWorkEveryTypeTests
    {
        // Six distinct types, each with two members leading to one object of the next: 64 paths
        // to the leaf, 127 objects, and no type that reaches itself.
        public class Fe0 { public Fe1? A { get; set; } public Fe1? B { get; set; } }
        public class Fe1 { public Fe2? A { get; set; } public Fe2? B { get; set; } }
        public class Fe2 { public Fe3? A { get; set; } public Fe3? B { get; set; } }
        public class Fe3 { public Fe4? A { get; set; } public Fe4? B { get; set; } }
        public class Fe4 { public Fe5? A { get; set; } public Fe5? B { get; set; } }
        public class Fe5 { public FeLeaf? A { get; set; } public FeLeaf? B { get; set; } }
        public class FeLeaf { public string Name { get; set; } = ""; }

        public class FeDto0 { public FeDto1? A { get; set; } public FeDto1? B { get; set; } }
        public class FeDto1 { public FeDto2? A { get; set; } public FeDto2? B { get; set; } }
        public class FeDto2 { public FeDto3? A { get; set; } public FeDto3? B { get; set; } }
        public class FeDto3 { public FeDto4? A { get; set; } public FeDto4? B { get; set; } }
        public class FeDto4 { public FeDto5? A { get; set; } public FeDto5? B { get; set; } }
        public class FeDto5 { public FeLeafDto? A { get; set; } public FeLeafDto? B { get; set; } }

        public class FeLeafDto
        {
            public static int Built;
            public FeLeafDto() { Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
        }

        private static Fe0 Ladder()
        {
            var leaf = new FeLeaf { Name = "leaf" };
            var f5 = new Fe5 { A = leaf, B = leaf };
            var f4 = new Fe4 { A = f5, B = f5 };
            var f3 = new Fe3 { A = f4, B = f4 };
            var f2 = new Fe2 { A = f3, B = f3 };
            var f1 = new Fe1 { A = f2, B = f2 };
            return new Fe0 { A = f1, B = f1 };
        }

        private static IMapper Configured() => new MapperConfiguration(c =>
        {
            c.CreateMap<Fe0, FeDto0>();
            c.CreateMap<Fe1, FeDto1>();
            c.CreateMap<Fe2, FeDto2>();
            c.CreateMap<Fe3, FeDto3>();
            c.CreateMap<Fe4, FeDto4>();
            c.CreateMap<Fe5, FeDto5>();
            c.CreateMap<FeLeaf, FeLeafDto>();
        }).CreateMapper();

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALadderOfDistinctConfiguredTypesIsCounted(bool typed)
        {
            var mapper = Configured();
            Func<FeDto0?> map = typed ? () => mapper.Map<Fe0, FeDto0>(Ladder()) : () => mapper.Map<FeDto0>(Ladder());

            FeLeafDto.Built = 0;
            Assert.Equal("leaf", WithLimit(200, map)!.B!.B!.B!.B!.B!.B!.Name);
            Assert.Equal(64, FeLeafDto.Built);

            FeLeafDto.Built = 0;
            Stopped(() => WithLimit(50, map));
            Assert.True(FeLeafDto.Built < 50, $"{FeLeafDto.Built} leaves");
        }
    }
}
