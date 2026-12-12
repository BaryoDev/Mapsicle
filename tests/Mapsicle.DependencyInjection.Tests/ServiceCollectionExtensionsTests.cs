using System;
using Mapsicle.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Mapsicle.DependencyInjection.Tests
{
    public class ServiceCollectionExtensionsTests
    {
        [Fact]
        public void AddMapsicle_RegistersAMapper_WithNoConfigurationAtAll()
        {
            // The whole point of the package. One call, no configure lambda, no CreateMap per pair.
            var provider = new ServiceCollection().AddMapsicle().BuildServiceProvider();

            var mapper = provider.GetRequiredService<IMapperInstance>();
            var dto = mapper.MapTo<UserDto>(new User { Id = 7, Name = "arnel" });

            Assert.NotNull(dto);
            Assert.Equal(7, dto!.Id);
            Assert.Equal("arnel", dto.Name);
        }

        [Fact]
        public void TheRegisteredMapper_IsASingleton()
        {
            // A mapper compiles a delegate per type pair on first use. A scoped or transient
            // registration would throw that away on every request, which is the difference between
            // a warm map and a cold one on every call.
            var provider = new ServiceCollection().AddMapsicle().BuildServiceProvider();

            Assert.Same(
                provider.GetRequiredService<IMapperInstance>(),
                provider.GetRequiredService<IMapperInstance>());
        }

        [Fact]
        public void AddMapsicle_WithOptions_AppliesThem()
        {
            var logged = new System.Collections.Generic.List<string>();
            var provider = new ServiceCollection()
                .AddMapsicle(o =>
                {
                    o.MaxDepth = 2;
                    o.Logger = logged.Add;
                })
                .BuildServiceProvider();

            var mapper = provider.GetRequiredService<IMapperInstance>();

            // A cycle, because an acyclic chain maps whole at any setting. A node can hold a node,
            // so its instances are checked from the first level and the repeat is caught where it
            // happens, whatever MaxDepth says. The logger shows the options reached the mapper.
            var root = new Node { Name = "0" };
            root.Child = new Node { Name = "1", Child = root };

            var result = mapper.MapTo<NodeDto>(root);

            Assert.NotNull(result);
            Assert.Equal("1", result!.Child?.Name);
            Assert.Null(result.Child!.Child);
            Assert.Contains(logged, line => line.Contains("Circular reference"));
        }

        [Fact]
        public void AddMapsicle_WithOptions_TheConfiguredDepthReachesTheMapper()
        {
            // The test above passes with any MaxDepth, because a node is checked from the first
            // level. An echo holds no member of its own type, so a repeat of it is caught only
            // past MaxDepth, and how often it is read shows which MaxDepth the mapper has.
            int ReadsWith(int maxDepth)
            {
                var mapper = new ServiceCollection()
                    .AddMapsicle(o => o.MaxDepth = maxDepth)
                    .BuildServiceProvider()
                    .GetRequiredService<IMapperInstance>();
                var echo = new Echo { Name = "e" };
                echo.Again = self => mapper.MapTo<EchoDto>(self);
                mapper.MapTo<EchoDto>(echo);
                return echo.Reads;
            }

            Assert.Equal(3, ReadsWith(2));
            Assert.Equal(6, ReadsWith(5));
        }

        [Fact]
        public void AddMapsicle_WithOptions_StillMapsNormally()
        {
            // Positive control for the test above: a depth ceiling that broke ordinary mapping
            // would satisfy it just as well.
            var provider = new ServiceCollection()
                .AddMapsicle(o => o.MaxCacheSize = 50)
                .BuildServiceProvider();

            var dto = provider.GetRequiredService<IMapperInstance>()
                .MapTo<UserDto>(new User { Id = 1, Name = "x" });

            Assert.Equal("x", dto!.Name);
        }

        [Fact]
        public void AddMapsicle_RejectsANullServiceCollection()
        {
            Assert.Throws<ArgumentNullException>(() => ((IServiceCollection)null!).AddMapsicle());
        }

        [Fact]
        public void AddMapsicle_RejectsANullConfigureCallback()
        {
            Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddMapsicle(null!));
        }

        public class User { public int Id { get; set; } public string? Name { get; set; } }
        public class UserDto { public int Id { get; set; } public string? Name { get; set; } }
        public class Node { public string? Name { get; set; } public Node? Child { get; set; } }
        public class NodeDto { public string? Name { get; set; } public NodeDto? Child { get; set; } }

        public class Echo
        {
            // A field: a delegate property can hold anything, so the type would be checked from the first level.
            public Func<Echo, EchoDto?>? Again;
            [IgnoreMap] public int Reads { get; set; }
            public string? Name { get; set; }

            public string? Back
            {
                get
                {
                    Reads++;
                    return Again?.Invoke(this)?.Name;
                }
            }
        }

        public class EchoDto { public string? Name { get; set; } public string? Back { get; set; } }
    }
}
