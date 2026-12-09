using System.Collections.Generic;
using System.Linq;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// A collection member whose source and destination have the same type was handed over whole
    /// unless every element was certain to have a pair. A pair for a derived type of the element,
    /// such as <c>CreateMap&lt;Admin, User&gt;()</c> with the password ignored, then never ran for
    /// an Admin held in a <c>List&lt;User&gt;</c>, so the Admin and its password came back, where a
    /// single member declared User was mapped through the pair.
    /// </summary>
    public class CollectionElementPairTests
    {
        public class CepUser
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class CepAdmin : CepUser
        {
            public string? Level { get; set; }
        }

        public class CepTeam
        {
            public CepUser? Lead { get; set; }
            public List<CepUser>? Members { get; set; }
            public CepUser[]? Staff { get; set; }
            public Dictionary<string, CepUser>? ByName { get; set; }
            public HashSet<CepUser>? Seen { get; set; }
            public IEnumerable<CepUser>? Rest { get; set; }
        }

        public class CepTeamView
        {
            public List<CepUser>? Members { get; set; }
        }

        private static IMapper AdminPasswordIgnored() =>
            new MapperConfiguration(c => c.CreateMap<CepAdmin, CepUser>().ForMember(d => d.Password, o => o.Ignore()))
                .CreateMapper();

        private static CepTeam TeamOf(params CepUser[] users) => new()
        {
            Lead = users[0],
            Members = users.ToList(),
            Staff = users.ToArray(),
            ByName = users.ToDictionary(u => u.Name),
            Seen = new HashSet<CepUser>(users),
            Rest = users.ToList(),
        };

        [Fact]
        public void AnElementOfADerivedTypeGoesThroughItsPairInEveryCollectionShape()
        {
            var mapper = AdminPasswordIgnored();
            var admin = new CepAdmin { Name = "root", Password = "hunter2", Level = "9" };
            var team = TeamOf(admin);

            var constructed = mapper.Map<CepTeam>(team)!;
            var onto = mapper.Map(team, new CepTeam());

            Assert.All(new[] { constructed, onto }, copy =>
            {
                Assert.Null(copy.Lead!.Password);
                Assert.Null(Assert.Single(copy.Members!).Password);
                Assert.Null(Assert.Single(copy.Staff!).Password);
                Assert.Null(copy.ByName!["root"].Password);
                Assert.Null(Assert.Single(copy.Seen!).Password);
                Assert.Null(Assert.Single(copy.Rest!).Password);
                Assert.Equal("root", copy.Members![0].Name);
            });
            Assert.Equal("hunter2", admin.Password);
        }

        [Fact]
        public void AHolderOfAnotherTypeMapsTheElementToo()
        {
            var mapper = AdminPasswordIgnored();
            var team = TeamOf(new CepAdmin { Name = "root", Password = "hunter2" });

            var view = mapper.Map<CepTeamView>(team)!;

            Assert.Equal("root", Assert.Single(view.Members!).Name);
            Assert.Null(view.Members![0].Password);
        }

        [Fact]
        public void AnElementNoPairAppliesToIsStillTheSameInstance()
        {
            // The control for the tests above: only the element the pair applies to is mapped.
            var mapper = AdminPasswordIgnored();
            var plain = new CepUser { Name = "ann", Password = "kept" };
            var team = TeamOf(new CepAdmin { Name = "root", Password = "hunter2" }, plain);

            var copy = mapper.Map<CepTeam>(team)!;

            Assert.NotSame(team.Members, copy.Members);
            Assert.Null(copy.Members![0].Password);
            Assert.Same(plain, copy.Members[1]);
            Assert.Same(plain, copy.Staff![1]);
            Assert.Same(plain, copy.ByName!["ann"]);
            Assert.Contains(plain, copy.Seen!);
        }

        [Fact]
        public void ACollectionNoPairCanApplyToIsStillHandedOverWhole()
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<CepAdmin, CepAdmin>()).CreateMapper();
            var team = new CepTeamView { Members = new List<CepUser> { new() { Name = "ann" } } };

            var copy = mapper.Map<CepTeamView>(team)!;

            // CepAdmin into CepAdmin cannot fill a CepUser element, so nothing is rebuilt.
            Assert.Same(team.Members, copy.Members);
        }
    }
}
