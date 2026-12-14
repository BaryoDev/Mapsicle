using System;
using Mapsicle.Fluent;
using Xunit;
using static Mapsicle.Fluent.Tests.GraphWorkBoundTests;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>Turns a static setting on, so nothing else in the assembly runs beside it.</summary>
    [CollectionDefinition("PreserveReferencesSetting", DisableParallelization = true)]
    public class PreserveReferencesSettingCollection
    {
    }

    /// <summary>The fluent mapper does not read <see cref="Mapper.PreserveReferences"/>.</summary>
    [Collection("PreserveReferencesSetting")]
    public class PreserveReferencesFluentTests : IDisposable
    {
        private readonly bool _saved = Mapper.PreserveReferences;

        public PreserveReferencesFluentTests() => Mapper.PreserveReferences = true;

        public void Dispose() => Mapper.PreserveReferences = _saved;

        [Theory]
        [MemberData(nameof(Doors), MemberType = typeof(GraphWorkBoundTests))]
        public void NineNodesMapAsWithTheSettingOff(Door door)
        {
            var mapper = NewMapper();
            FgNodeDto.Built = 0;

            var dto = Through(door, mapper, Complete(9))[0];

            Assert.Equal(8, dto!.Links.Count);
            Assert.Equal(NineNodeCopies, FgNodeDto.Built);
        }

        public class PrCoreNodeDto
        {
            public static int Built;
            public PrCoreNodeDto() { System.Threading.Interlocked.Increment(ref Built); }
            public string Name { get; set; } = "";
            public System.Collections.Generic.List<PrCoreNodeDto> Links { get; set; } = new();
        }

        /// <summary>A pair the fluent mapper is given, whose node it hands to the core, having no map for it.</summary>
        public class PrWrap { public FgNode? Node { get; set; } }

        public class PrWrapDto { public PrCoreNodeDto? Node { get; set; } }

        /// <summary>A core source whose getter runs a fluent map, then a graph the core maps itself.</summary>
        public class PrCoreOuter
        {
            [IgnoreMap] public IMapper? Fluent { get; set; }
            [IgnoreMap] public FgNode? Inner { get; set; }

            public string Fluented => Fluent!.Map<PrWrapDto>(new PrWrap { Node = Inner })!.Node!.Name;

            public FgNode? After { get; set; }
        }

        public class PrCoreOuterDto
        {
            public string Fluented { get; set; } = "";
            public PrCoreNodeDto? After { get; set; }
        }

        [Fact]
        public void AFluentMapInsideACoreMapFollowsTheRuleWithTheSettingOff()
        {
            // The core call reads the setting on. The fluent map inside it does not, nor does the
            // core map of the node it has no map for, and the core call has the setting back once
            // the fluent map returns: its own graph is built once per node.
            var fluent = new MapperConfiguration(c => c.CreateMap<PrWrap, PrWrapDto>()).CreateMapper();
            var source = new PrCoreOuter { Fluent = fluent, Inner = Complete(9), After = Complete(9) };
            PrCoreNodeDto.Built = 0;

            var dto = Mapper.MapTo<PrCoreOuterDto>(source)!;

            Assert.Equal("n0", dto.Fluented);
            Assert.Equal(NineNodeCopies + 9, PrCoreNodeDto.Built);
            Assert.Same(dto.After, dto.After!.Links[0].Links[0]);
        }

        /// <summary>A fluent source whose getter runs a core map.</summary>
        public class PrFluentOuter
        {
            [IgnoreMap] public FgNode? Inner { get; set; }

            public string Cored => Mapper.MapTo<PrCoreNodeDto>(Inner)!.Name;
        }

        public class PrFluentOuterDto { public string Cored { get; set; } = ""; }

        [Fact]
        public void ACoreMapInsideAFluentMapFollowsTheRuleWithTheSettingOff()
        {
            // The setting is read when a call opens. The core map is not a call of its own here:
            // it runs inside the fluent map's call, which has the setting off.
            var mapper = new MapperConfiguration(c => c.CreateMap<PrFluentOuter, PrFluentOuterDto>()).CreateMapper();
            PrCoreNodeDto.Built = 0;

            var dto = mapper.Map<PrFluentOuterDto>(new PrFluentOuter { Inner = Complete(9) })!;

            Assert.Equal("n0", dto.Cored);
            Assert.Equal(NineNodeCopies, PrCoreNodeDto.Built);
        }
    }
}
