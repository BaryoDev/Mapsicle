using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// A destination the fluent mapper builds through its constructor maps each member once, and
    /// only when the parent pair's rules for that member let it.
    /// </summary>
    /// <remarks>
    /// The constructor mapped a nested pair before the parent's <c>Condition</c> or <c>Ignore</c>
    /// was asked, so the nested pair's BeforeMap and AfterMap ran for a member left out, and a hook
    /// that threw failed a map that 2.6.0 completed. A member whose condition held was mapped by
    /// the constructor and again by the conditional pass, and a collection with no setter that the
    /// constructor filled was cleared and filled again, so each element's hooks ran twice.
    /// </remarks>
    public class ConstructedMemberRuleTests
    {
        public sealed class CmrCount
        {
            public int Before;
            public int After;
        }

        public class CmrChild
        {
            public string Name { get; set; } = "";
        }

        public class CmrChildView
        {
            public string Name { get; set; } = "";
        }

        public class CmrParent
        {
            public CmrChild? Child { get; set; }
            public string Title { get; set; } = "";
        }

        public record CmrParentRecord(CmrChildView? Child, string Title);

        public class CmrParentClass
        {
            public CmrParentClass(string title) => Title = title;

            public string Title { get; }
            public CmrChildView? Child { get; set; }
        }

        public class CmrParentPlain
        {
            public string Title { get; set; } = "";
            public CmrChildView? Child { get; set; }
        }

        public enum Rule { ConditionFalse, Ignore, ConditionTrue, ResolveUsing }

        private static IMapper Mapper(Rule rule, CmrCount count, bool hookThrows)
        {
            return new MapperConfiguration(c =>
            {
                c.CreateMap<CmrChild, CmrChildView>()
                    .BeforeMap((s, d) =>
                    {
                        count.Before++;
                        if (hookThrows) throw new InvalidOperationException("the child pair ran");
                    })
                    .AfterMap((s, d) => count.After++);

                Apply(c.CreateMap<CmrParent, CmrParentRecord>(), d => d.Child, rule);
                Apply(c.CreateMap<CmrParent, CmrParentClass>(), d => d.Child, rule);
                Apply(c.CreateMap<CmrParent, CmrParentPlain>(), d => d.Child, rule);
            }).CreateMapper();
        }

        private static void Apply<TDest>(
            ITypeMapExpression<CmrParent, TDest> map, Expression<Func<TDest, CmrChildView?>> child, Rule rule)
        {
            switch (rule)
            {
                case Rule.ConditionFalse:
                    map.ForMember(child, o => o.Condition(_ => false));
                    break;
                case Rule.Ignore:
                    map.ForMember(child, o => o.Ignore());
                    break;
                case Rule.ConditionTrue:
                    map.ForMember(child, o => o.Condition(_ => true));
                    break;
                case Rule.ResolveUsing:
                    map.ForMember(child, o => o.ResolveUsing(_ => new CmrChildView { Name = "fixed" }));
                    break;
            }
        }

        private static CmrParent Source() => new() { Child = new CmrChild { Name = "kid" }, Title = "t" };

        private static CmrChildView? MapChild(IMapper mapper, string destination, bool typed) => destination switch
        {
            "record" => typed ? mapper.Map<CmrParent, CmrParentRecord>(Source())!.Child : mapper.Map<CmrParentRecord>(Source())!.Child,
            "class" => typed ? mapper.Map<CmrParent, CmrParentClass>(Source())!.Child : mapper.Map<CmrParentClass>(Source())!.Child,
            "plain" => typed ? mapper.Map<CmrParent, CmrParentPlain>(Source())!.Child : mapper.Map<CmrParentPlain>(Source())!.Child,
            "list" => typed
                ? mapper.Map<List<CmrParent>, List<CmrParentRecord>>(new List<CmrParent> { Source() })![0].Child
                : mapper.Map<List<CmrParentRecord>>(new List<CmrParent> { Source() })![0].Child,
            _ => throw new ArgumentOutOfRangeException(nameof(destination)),
        };

        public static IEnumerable<object[]> Destinations()
        {
            foreach (var destination in new[] { "record", "class", "plain", "list" })
            {
                foreach (var typed in new[] { false, true })
                {
                    yield return new object[] { destination, typed };
                }
            }
        }

        [Theory]
        [MemberData(nameof(Destinations))]
        public void AConditionThatFailsKeepsTheNestedPairFromRunning(string destination, bool typed)
        {
            var count = new CmrCount();
            var mapper = Mapper(Rule.ConditionFalse, count, hookThrows: true);

            Assert.Null(MapChild(mapper, destination, typed));
            Assert.Equal(0, count.Before);
        }

        [Theory]
        [MemberData(nameof(Destinations))]
        public void AnIgnoredMemberKeepsTheNestedPairFromRunning(string destination, bool typed)
        {
            var count = new CmrCount();
            var mapper = Mapper(Rule.Ignore, count, hookThrows: true);

            Assert.Null(MapChild(mapper, destination, typed));
            Assert.Equal(0, count.Before);
        }

        [Theory]
        [MemberData(nameof(Destinations))]
        public void AConditionThatHoldsMapsTheNestedPairOnce(string destination, bool typed)
        {
            var count = new CmrCount();
            var mapper = Mapper(Rule.ConditionTrue, count, hookThrows: false);

            Assert.Equal("kid", MapChild(mapper, destination, typed)!.Name);
            Assert.Equal(1, count.Before);
            Assert.Equal(1, count.After);
        }

        [Theory]
        [MemberData(nameof(Destinations))]
        public void AResolverReplacesTheMemberWithoutRunningTheNestedPair(string destination, bool typed)
        {
            var count = new CmrCount();
            var mapper = Mapper(Rule.ResolveUsing, count, hookThrows: true);

            Assert.Equal("fixed", MapChild(mapper, destination, typed)!.Name);
            Assert.Equal(0, count.Before);
        }

        public class CmrLine
        {
            public string Sku { get; set; } = "";
        }

        public class CmrLineView
        {
            public string Sku { get; set; } = "";
        }

        public class CmrOrder
        {
            public string Name { get; set; } = "";
            public List<CmrLine> Lines { get; set; } = new();
        }

        public class CmrOrderView
        {
            public CmrOrderView(List<CmrLineView> lines, string name)
            {
                Lines = lines;
                Name = name;
            }

            public List<CmrLineView> Lines { get; }
            public string Name { get; }
        }

        public class CmrOrderFilled
        {
            public CmrOrderFilled(string name) => Name = name;

            public List<CmrLineView> Lines { get; } = new();
            public string Name { get; }
        }

        private static CmrOrder Order() => new()
        {
            Name = "o",
            Lines = { new CmrLine { Sku = "a" }, new CmrLine { Sku = "b" } },
        };

        [Fact]
        public void ACollectionTheConstructorFillsIsNotFilledAgain()
        {
            var count = new CmrCount();
            var mapper = new MapperConfiguration(c => c.CreateMap<CmrLine, CmrLineView>().AfterMap((s, d) => count.After++))
                .CreateMapper();

            var view = mapper.Map<CmrOrderView>(Order())!;
            var typed = mapper.Map<CmrOrder, CmrOrderView>(Order())!;
            var listed = mapper.Map<List<CmrOrderView>>(new List<CmrOrder> { Order() })!;

            Assert.Equal(new[] { "a", "b" }, view.Lines.ConvertAll(l => l.Sku));
            Assert.Equal(2, typed.Lines.Count);
            Assert.Equal(2, listed[0].Lines.Count);
            Assert.Equal(6, count.After);
        }

        [Fact]
        public void Control_ACollectionTheConstructorDoesNotTakeIsStillFilled()
        {
            var count = new CmrCount();
            var mapper = new MapperConfiguration(c => c.CreateMap<CmrLine, CmrLineView>().AfterMap((s, d) => count.After++))
                .CreateMapper();

            var view = mapper.Map<CmrOrderFilled>(Order())!;

            Assert.Equal(new[] { "a", "b" }, view.Lines.ConvertAll(l => l.Sku));
            Assert.Equal(2, count.After);
        }

        public class CmrUser
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class CmrAdmin : CmrUser
        {
        }

        public class CmrTeam
        {
            public List<CmrUser> Members { get; set; } = new();
        }

        public class CmrTeamView
        {
            public CmrTeamView(List<CmrUser> members) => Members = members;

            public List<CmrUser> Members { get; }
        }

        [Fact]
        public void ACollectionOfTheSameTypeTheConstructorTakesIsMappedAndTheSourceKept()
        {
            // The pass that filled a collection with no setter cleared it first. Handed the
            // source's own list by the constructor, it cleared the source, and the team came back
            // with no members on either side.
            var mapper = new MapperConfiguration(c => c.CreateMap<CmrAdmin, CmrUser>().ForMember(d => d.Password, o => o.Ignore()))
                .CreateMapper();
            var team = new CmrTeam { Members = { new CmrAdmin { Name = "root", Password = "hunter2" } } };

            var view = mapper.Map<CmrTeamView>(team)!;

            Assert.Single(team.Members);
            var member = Assert.Single(view.Members);
            Assert.Equal("root", member.Name);
            Assert.Null(member.Password);
        }
    }
}
