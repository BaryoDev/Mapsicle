using System.Linq;
using Mapsicle.Audit;
using Mapsicle.Caching;
using Mapsicle.Fluent;
using Mapsicle.NamingConventions;
using Microsoft.Extensions.Caching.Memory;
using Xunit;

namespace Mapsicle.Caching.Tests
{
    /// <summary>
    /// A fluent mapper wrapped in <see cref="CachedMapper"/> still answers for its configuration.
    /// </summary>
    /// <remarks>
    /// Audit and NamingConventions read the configuration to learn which members a pair ignores.
    /// Both asked whether the mapper was the fluent one, and a cached mapper is not, so they saw
    /// no configuration. The audit entry for an ignored password said it was mapped and held the
    /// password, and the convention pass copied an ignored member into the result.
    /// </remarks>
    public class WrappedMapperConfigurationTests
    {
        public class WmcUser
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class WmcUserView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

#pragma warning disable IDE1006
        public class WmcSnakeUser
        {
            public string? user_name { get; set; }
            public string? pass_word { get; set; }
        }
#pragma warning restore IDE1006

        public class WmcPascalUser
        {
            public string? UserName { get; set; }
            public string? PassWord { get; set; }
        }

        private static IMapper Fluent() => new MapperConfiguration(c =>
        {
            c.CreateMap<WmcUser, WmcUserView>().ForMember(d => d.Password, o => o.Ignore());
            c.CreateMap<WmcSnakeUser, WmcPascalUser>().ForMember(d => d.PassWord, o => o.Ignore());
        }).CreateMapper();

        private static IMapper Wrapped(IMapper inner) =>
            new CachedMapper(inner, new MemoryCache(new MemoryCacheOptions()));

        private static PropertyMappingInfo PasswordEntry(IMapper mapper) =>
            mapper.MapWithAudit<WmcUser, WmcUserView>(new WmcUser { Name = "ann", Password = "hunter2" })
                .Audit.PropertyMappings.Single(p => p.PropertyName == "Password");

        [Fact]
        public void AnIgnoredMemberStaysOutOfTheAuditWhenTheMapperIsWrapped()
        {
            var entry = PasswordEntry(Wrapped(Fluent()));

            Assert.False(entry.WasMapped);
            Assert.Null(entry.SourceValue);
        }

        [Fact]
        public void AMapperWrappedTwiceStillAnswers()
        {
            var entry = PasswordEntry(Wrapped(Wrapped(Fluent())));

            Assert.False(entry.WasMapped);
            Assert.Null(entry.SourceValue);
        }

        [Fact]
        public void Control_TheUnwrappedMapperKeepsItOutOfTheAudit()
        {
            var entry = PasswordEntry(Fluent());

            Assert.False(entry.WasMapped);
            Assert.Null(entry.SourceValue);
        }

        [Fact]
        public void Control_AMemberThatIsMappedIsStillAuditedThroughTheWrapper()
        {
            var audit = Wrapped(Fluent())
                .MapWithAudit<WmcUser, WmcUserView>(new WmcUser { Name = "ann", Password = "hunter2" });
            var entry = audit.Audit.PropertyMappings.Single(p => p.PropertyName == "Name");

            Assert.Equal("ann", audit.Value!.Name);
            Assert.True(entry.WasMapped);
            Assert.Equal("ann", entry.SourceValue);
        }

        [Fact]
        public void TheConventionPassLeavesAnIgnoredMemberAloneWhenTheMapperIsWrapped()
        {
            var source = new WmcSnakeUser { user_name = "ann", pass_word = "hunter2" };

            var result = Wrapped(Fluent()).MapWithConvention<WmcSnakeUser, WmcPascalUser>(
                source, NamingConvention.SnakeCase, NamingConvention.PascalCase)!;

            Assert.Equal("ann", result.UserName);
            Assert.Null(result.PassWord);
        }

        [Fact]
        public void Control_TheConventionPassThroughTheUnwrappedMapper()
        {
            var source = new WmcSnakeUser { user_name = "ann", pass_word = "hunter2" };

            var result = Fluent().MapWithConvention<WmcSnakeUser, WmcPascalUser>(
                source, NamingConvention.SnakeCase, NamingConvention.PascalCase)!;

            Assert.Equal("ann", result.UserName);
            Assert.Null(result.PassWord);
        }
    }
}
