using System;
using System.Collections.Generic;
using System.Linq;
using Mapsicle.Fluent;
using Mapsicle.Validation;
using Xunit;

namespace Mapsicle.Validation.Tests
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
            OlHook.Graph = null;
        }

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

        [Fact]
        public void MapAndValidateAllDoesNotReadTheSetting()
        {
            // The setting is on: a core map on its own builds each of the nine nodes once.
            OlNodeDto.Built = 0;
            Assert.NotNull(Mapper.MapTo<OlNodeDto>(Complete(9)));
            Assert.Equal(9, OlNodeDto.Built);

            OlHook.Graph = Complete(9);
            OlNodeDto.Built = 0;

            Assert.Single(new MapperConfiguration(c => c.CreateMap<OlHook, OlHookDto>()).CreateMapper().MapAndValidateAll<OlHook, OlHookDto, OlHookDtoValidator>(new[] { new OlHook() }).ValidItems);

            Assert.Equal(NineNodeCopies, OlNodeDto.Built);
        }
    }
}
