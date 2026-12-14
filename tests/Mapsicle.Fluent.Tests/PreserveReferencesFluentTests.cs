using System;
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
    }
}
