using System;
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

        // ---- Dictionary keys ------------------------------------------------------------------------
        // A key was handed over as it was whenever it already had the key type, so a pair that
        // applied to it never ran, and a dictionary whose only configured type was its key was not
        // rebuilt at all.

        public class CepKeyed
        {
            public Dictionary<CepUser, int>? Scores { get; set; }
            public Dictionary<CepUser, CepUser>? Pairs { get; set; }
        }

        public class CepSourceKey
        {
            public int Id { get; set; }
            public string Note { get; set; } = "";
        }

        public record CepDestKey(int Id);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AKeyGoesThroughThePairThatAppliesToIt(bool derivedPair)
        {
            var mapper = new MapperConfiguration(c =>
            {
                if (derivedPair) c.CreateMap<CepAdmin, CepUser>().ForMember(d => d.Password, o => o.Ignore());
                else c.CreateMap<CepUser, CepUser>().ForMember(d => d.Password, o => o.Ignore());
            }).CreateMapper();
            var admin = new CepAdmin { Name = "root", Password = "hunter2" };
            var keyed = new CepKeyed
            {
                Scores = new Dictionary<CepUser, int> { [admin] = 3 },
                Pairs = new Dictionary<CepUser, CepUser> { [admin] = admin },
            };

            var copy = mapper.Map<CepKeyed>(keyed)!;
            var top = mapper.Map<Dictionary<CepUser, int>>(keyed.Scores)!;

            var score = Assert.Single(copy.Scores!);
            Assert.Equal("root", score.Key.Name);
            Assert.Null(score.Key.Password);
            Assert.Equal(3, score.Value);

            // A key and a value of the same configured type both go through the pair.
            var pair = Assert.Single(copy.Pairs!);
            Assert.Null(pair.Key.Password);
            Assert.Null(pair.Value.Password);

            Assert.Null(Assert.Single(top).Key.Password);
            Assert.Equal("hunter2", admin.Password);
        }

        [Fact]
        public void TwoSourceKeysThatMapToOneDestinationKeyThrowInsteadOfOverwriting()
        {
            var mapper = new MapperConfiguration(c => c.CreateMap<CepSourceKey, CepDestKey>()).CreateMapper();
            var source = new Dictionary<CepSourceKey, int>
            {
                [new CepSourceKey { Id = 1, Note = "a" }] = 1,
                [new CepSourceKey { Id = 1, Note = "b" }] = 2,
            };

            var thrown = Assert.Throws<InvalidOperationException>(() => mapper.Map<Dictionary<CepDestKey, int>>(source));

            Assert.Contains("same CepDestKey key", thrown.Message);
        }

        [Fact]
        public void AKeyNoPairAppliesToIsStillTheSameInstance()
        {
            var mapper = AdminPasswordIgnored();
            var plain = new CepUser { Name = "ann", Password = "kept" };
            var keyed = new CepKeyed { Scores = new Dictionary<CepUser, int> { [plain] = 1, [new CepAdmin { Name = "root", Password = "x" }] = 2 } };

            var copy = mapper.Map<CepKeyed>(keyed)!;

            Assert.Contains(plain, copy.Scores!.Keys);
            Assert.All(copy.Scores!.Keys.Where(k => k.Name == "root"), k => Assert.Null(k.Password));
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
