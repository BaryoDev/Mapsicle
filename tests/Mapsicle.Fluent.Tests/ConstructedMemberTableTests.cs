using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// What each kind of member of a destination built through its constructor gets, for each
    /// rule the pair can put on it, through <c>Map&lt;T&gt;</c>, <c>Map&lt;S, D&gt;</c> and a list.
    /// </summary>
    /// <remarks>
    /// The expected value in every cell is what 2.6.0 returned, with one exception: a collection
    /// with no setter that the constructor took from the source's own list of the same type. The
    /// pass that filled it cleared it first, so 2.6.0 emptied the source and returned nothing; it
    /// is now a new list mapped through the pairs that apply to its elements.
    ///
    /// A nested pair's hooks run once for a member that is mapped and never for one a rule leaves
    /// out. In 2.6.0 that held because the core built the destination with its own mapper and the
    /// fluent passes mapped the member afterwards, which is the double build this release removed.
    /// </remarks>
    public class ConstructedMemberTableTests
    {
        public sealed class CmtCount
        {
            public int Child;
            public int Line;
            public int Addr;
        }

        public class CmtAddr
        {
            public string City { get; set; } = "";
        }

        public class CmtAddrView
        {
            public string City { get; set; } = "";
        }

        public class CmtChild
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class CmtChildView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class CmtLine
        {
            public string Sku { get; set; } = "";
        }

        public class CmtLineView
        {
            public string Sku { get; set; } = "";
        }

        public class CmtUser
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class CmtSource
        {
            public string Name { get; set; } = "";
            public CmtChild? Child { get; set; }
            public CmtUser? Owner { get; set; }
            public List<CmtLine> Lines { get; set; } = new();
            public List<CmtUser> Users { get; set; } = new();
            public CmtAddr? Home { get; set; }
        }

        // A constructor parameter whose member has a setter, a positional record.
        public record CmtParamAndSetter(CmtChildView? Child, string Name);

        // A member with a setter the constructor does not take.
        public class CmtSetterOnly
        {
            public CmtSetterOnly(string name) => Name = name;

            public string Name { get; }
            public CmtChildView? Child { get; set; }
        }

        public class CmtRejectsNull
        {
            public CmtRejectsNull(CmtChildView child) => Child = child ?? throw new ArgumentNullException(nameof(child));

            public CmtChildView? Child { get; set; }
        }

        // The parameter shares the member's name but not its type, so it does not fill it.
        public class CmtParamOfAnotherType
        {
            public CmtParamOfAnotherType(string child) => Summary = child;

            public string Summary { get; }
            public CmtChildView? Child { get; set; }
        }

        public record CmtSameTypePair(CmtUser? Owner, string Name);

        // A constructor parameter whose member has no setter.
        public class CmtParamOnly
        {
            public CmtParamOnly(CmtChildView? child) => Child = child;

            public CmtChildView? Child { get; }
        }

        public class CmtCollectionTaken
        {
            public CmtCollectionTaken(List<CmtLineView> lines) => Lines = lines;

            public List<CmtLineView> Lines { get; }
        }

        public class CmtSameTypeCollectionTaken
        {
            public CmtSameTypeCollectionTaken(List<CmtUser> users) => Users = users;

            public List<CmtUser> Users { get; }
        }

        public class CmtCollectionNotTaken
        {
            public CmtCollectionNotTaken(string name)
            {
            }

            public List<CmtLineView> Lines { get; } = new();
        }

        // A constructor that takes a parameter named like a member does not have to store it. 2.6.0
        // mapped such a member again after construction, so what the constructor did with the
        // parameter did not matter.
        public class CmtParamDropped
        {
            public CmtParamDropped(CmtChildView child)
            {
            }

            public CmtChildView? Child { get; set; }
        }

        public class CmtParamCopied
        {
            public CmtParamCopied(CmtChildView child) => Child = new CmtChildView { Name = child.Name + "!copy" };

            public CmtChildView? Child { get; set; }
        }

        public class CmtCollectionDropped
        {
            public CmtCollectionDropped(List<CmtLineView> lines)
            {
            }

            public List<CmtLineView> Lines { get; } = new();
        }

        public class CmtCollectionCopied
        {
            public CmtCollectionCopied(List<CmtLineView> lines) => Lines = new List<CmtLineView>(lines);

            public List<CmtLineView> Lines { get; }
        }

        // Several parameters: the rule's member, one with a pair and a hook, and a plain one.
        public class CmtTwoHomeDropped
        {
            public CmtTwoHomeDropped(CmtChildView child, CmtAddrView home) => Child = child;

            public CmtChildView? Child { get; set; }
            public CmtAddrView? Home { get; set; }
        }

        public class CmtTwoChildDropped
        {
            public CmtTwoChildDropped(CmtChildView child, CmtAddrView home) => Home = home;

            public CmtChildView? Child { get; set; }
            public CmtAddrView? Home { get; set; }
        }

        public class CmtThreeHomeStored
        {
            public CmtThreeHomeStored(CmtChildView child, CmtAddrView home, string name) => Home = home;

            public CmtChildView? Child { get; set; }
            public CmtAddrView? Home { get; set; }
            public string? Name { get; set; }
        }

        public class CmtThreeAllStored
        {
            public CmtThreeAllStored(CmtChildView child, CmtAddrView home, string name)
            {
                Child = child;
                Home = home;
                Name = name;
            }

            public CmtChildView? Child { get; set; }
            public CmtAddrView? Home { get; set; }
            public string? Name { get; set; }
        }

        public class CmtThreeNoneStored
        {
            public CmtThreeNoneStored(CmtChildView child, CmtAddrView home, string name)
            {
            }

            public CmtChildView? Child { get; set; }
            public CmtAddrView? Home { get; set; }
            public string? Name { get; set; }
        }

        // A setter with no getter. No rule can name it, so every rule row expects it mapped.
        public class CmtWriteOnly
        {
            private CmtChildView? _child;

            public CmtWriteOnly(CmtChildView child)
            {
            }

            public CmtChildView Child { set => _child = value; }

            public CmtChildView? Held => _child;
        }

        // A constructor-held collection that holds its own source, mapped onto the same type.
        public class CmtLoop
        {
            public CmtLoop(List<CmtLoop> children) => Children = children;

            public string Name { get; set; } = "";
            public string? Secret { get; set; }
            public List<CmtLoop> Children { get; }
        }

        private static readonly string[] Rules = { "none", "Ignore", "ConditionTrue", "ConditionFalse", "MapFrom", "ResolveUsing" };
        private static readonly string[] Entries = { "Map<T>", "Map<S,D>", "list" };

        private static readonly string[] Kinds =
        {
            "param and setter", "setter only", "rejects null", "param of another type", "same-type pair",
            "param only", "collection taken", "same-type collection taken", "collection not taken",
            "param dropped", "param copied", "collection dropped", "collection copied",
            "two, home dropped", "two, child dropped", "three, home stored", "three, all stored", "three, none stored",
            "write-only member", "self-containing collection",
        };

        public static IEnumerable<object[]> Cells() =>
            from kind in Kinds
            from rule in Rules
            from entry in Entries
            select new object[] { kind, rule, entry };

        private static void Apply<TDest, TMember>(
            ITypeMapExpression<CmtSource, TDest> map, Expression<Func<TDest, TMember>> member, string rule,
            Func<TMember> resolved, Expression<Func<CmtSource, TMember>> from)
        {
            switch (rule)
            {
                case "Ignore": map.ForMember(member, o => o.Ignore()); break;
                case "ConditionTrue": map.ForMember(member, o => o.Condition(_ => true)); break;
                case "ConditionFalse": map.ForMember(member, o => o.Condition(_ => false)); break;
                case "MapFrom": map.ForMember(member, o => o.MapFrom(from)); break;
                case "ResolveUsing": map.ForMember(member, o => o.ResolveUsing(_ => resolved())); break;
            }
        }

        private static IMapper Mapper(string rule, CmtCount count) => new MapperConfiguration(c =>
        {
            c.CreateMap<CmtChild, CmtChildView>().ForMember(d => d.Password, o => o.Ignore()).BeforeMap((s, d) => count.Child++);
            c.CreateMap<CmtLine, CmtLineView>().AfterMap((s, d) => count.Line++);
            c.CreateMap<CmtUser, CmtUser>().ForMember(d => d.Password, o => o.Ignore());

            Expression<Func<CmtSource, CmtChildView?>> child = s => new CmtChildView { Name = "from" };
            Func<CmtChildView?> resolved = () => new CmtChildView { Name = "resolved" };
            Expression<Func<CmtSource, List<CmtLineView>>> lines = s => new List<CmtLineView>();
            Func<List<CmtLineView>> noLines = () => new List<CmtLineView>();
            Expression<Func<CmtSource, List<CmtUser>>> users = s => new List<CmtUser>();
            Func<List<CmtUser>> noUsers = () => new List<CmtUser>();

            Apply(c.CreateMap<CmtSource, CmtParamAndSetter>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtSetterOnly>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtRejectsNull>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtParamOfAnotherType>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtSameTypePair>(), d => d.Owner, rule, () => new CmtUser { Name = "resolved" }, s => new CmtUser { Name = "from" });
            Apply(c.CreateMap<CmtSource, CmtParamOnly>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtCollectionTaken>(), d => d.Lines, rule, noLines, lines);
            Apply(c.CreateMap<CmtSource, CmtSameTypeCollectionTaken>(), d => d.Users, rule, noUsers, users);
            Apply(c.CreateMap<CmtSource, CmtCollectionNotTaken>(), d => d.Lines, rule, noLines, lines);
            c.CreateMap<CmtAddr, CmtAddrView>().AfterMap((s, d) =>
            {
                count.Addr++;
                d.City += "!hook";
            });
            Apply(c.CreateMap<CmtSource, CmtParamDropped>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtParamCopied>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtCollectionDropped>(), d => d.Lines, rule, noLines, lines);
            Apply(c.CreateMap<CmtSource, CmtCollectionCopied>(), d => d.Lines, rule, noLines, lines);
            Apply(c.CreateMap<CmtSource, CmtTwoHomeDropped>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtTwoChildDropped>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtThreeHomeStored>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtThreeAllStored>(), d => d.Child, rule, resolved, child);
            Apply(c.CreateMap<CmtSource, CmtThreeNoneStored>(), d => d.Child, rule, resolved, child);
            c.CreateMap<CmtSource, CmtWriteOnly>();
            c.CreateMap<CmtLoop, CmtLoop>().ForMember(d => d.Secret, o => o.Ignore());
        }).CreateMapper();

        private static CmtSource Source() => new()
        {
            Name = "n",
            Child = new CmtChild { Name = "kid", Password = "pw" },
            Owner = new CmtUser { Name = "own", Password = "pw" },
            Home = new CmtAddr { City = "c" },
            Lines = { new CmtLine { Sku = "a" }, new CmtLine { Sku = "b" } },
            Users = { new CmtUser { Name = "u", Password = "pw" } },
        };

        private static T MapOne<T>(IMapper mapper, CmtSource source, string entry) => entry switch
        {
            "Map<T>" => mapper.Map<T>(source)!,
            "Map<S,D>" => mapper.Map<CmtSource, T>(source)!,
            _ => mapper.Map<List<CmtSource>, List<T>>(new List<CmtSource> { source })![0],
        };

        // The child a member with a setter ends with: mapped through its pair, left out, or the
        // value the rule names.
        private static string? ExpectedChild(string rule) => rule switch
        {
            "Ignore" or "ConditionFalse" => null,
            "MapFrom" => "from",
            "ResolveUsing" => "resolved",
            _ => "kid",
        };

        [Theory]
        [MemberData(nameof(Cells))]
        public void EachMemberKindFollowsTheRuleItHad(string kind, string rule, string entry)
        {
            var count = new CmtCount();
            var mapper = Mapper(rule, count);
            var source = Source();
            var mapsChild = rule is "none" or "ConditionTrue";

            switch (kind)
            {
                case "param and setter":
                    AssertChild(MapOne<CmtParamAndSetter>(mapper, source, entry).Child, rule, count, mapsChild);
                    break;

                case "setter only":
                    AssertChild(MapOne<CmtSetterOnly>(mapper, source, entry).Child, rule, count, mapsChild);
                    break;

                case "rejects null":
                    // The constructor is given the convention value, as in 2.6.0, and the rule is
                    // applied after it, so a rule that leaves the member out does not throw.
                    AssertChild(MapOne<CmtRejectsNull>(mapper, source, entry).Child, rule, count, mapsChild);
                    break;

                case "param of another type":
                    {
                        var view = MapOne<CmtParamOfAnotherType>(mapper, source, entry);
                        Assert.Equal(source.Child!.ToString(), view.Summary);
                        AssertChild(view.Child, rule, count, mapsChild);
                        break;
                    }

                case "same-type pair":
                    {
                        var owner = MapOne<CmtSameTypePair>(mapper, source, entry).Owner;
                        var expected = ExpectedChild(rule) is { } name ? (name == "kid" ? "own" : name) : null;
                        Assert.Equal(expected, owner?.Name);
                        if (owner != null)
                        {
                            Assert.NotSame(source.Owner, owner);
                            Assert.Null(owner.Password);
                        }
                        break;
                    }

                case "param only":
                    {
                        // No setter, so no rule applies to it, as in 2.6.0.
                        var child = MapOne<CmtParamOnly>(mapper, source, entry).Child;
                        Assert.Equal("kid", child?.Name);
                        break;
                    }

                case "collection taken":
                    {
                        // No setter, so no rule applies; each element is mapped once.
                        var lines = MapOne<CmtCollectionTaken>(mapper, source, entry).Lines;
                        Assert.Equal(new[] { "a", "b" }, lines.Select(l => l.Sku));
                        Assert.Equal(2, count.Line);
                        break;
                    }

                case "same-type collection taken":
                    {
                        var users = MapOne<CmtSameTypeCollectionTaken>(mapper, source, entry).Users;
                        var user = Assert.Single(users);
                        Assert.Equal("u", user.Name);
                        Assert.Null(user.Password);
                        Assert.NotSame(source.Users, users);
                        Assert.Single(source.Users);
                        break;
                    }

                case "collection not taken":
                    {
                        var lines = MapOne<CmtCollectionNotTaken>(mapper, source, entry).Lines;
                        Assert.Equal(new[] { "a", "b" }, lines.Select(l => l.Sku));
                        Assert.Equal(2, count.Line);
                        break;
                    }

                case "param dropped":
                    AssertChild(MapOne<CmtParamDropped>(mapper, source, entry).Child, rule, count, mapsChild);
                    break;

                case "param copied":
                    // 2.6.0 mapped the member again after construction, over the constructor's copy.
                    AssertChild(MapOne<CmtParamCopied>(mapper, source, entry).Child, rule, count, mapsChild);
                    break;

                case "collection dropped":
                    {
                        var lines = MapOne<CmtCollectionDropped>(mapper, source, entry).Lines;
                        Assert.Equal(new[] { "a", "b" }, lines.Select(l => l.Sku));
                        Assert.Equal(2, count.Line);
                        break;
                    }

                case "collection copied":
                    {
                        var lines = MapOne<CmtCollectionCopied>(mapper, source, entry).Lines;
                        Assert.Equal(new[] { "a", "b" }, lines.Select(l => l.Sku));
                        Assert.Equal(2, count.Line);
                        break;
                    }

                case "two, home dropped":
                    {
                        var view = MapOne<CmtTwoHomeDropped>(mapper, source, entry);
                        AssertChild(view.Child, rule, count, mapsChild);
                        AssertHome(view.Home, count);
                        break;
                    }

                case "two, child dropped":
                    {
                        var view = MapOne<CmtTwoChildDropped>(mapper, source, entry);
                        AssertChild(view.Child, rule, count, mapsChild);
                        AssertHome(view.Home, count);
                        break;
                    }

                case "three, home stored":
                    {
                        var view = MapOne<CmtThreeHomeStored>(mapper, source, entry);
                        AssertChild(view.Child, rule, count, mapsChild);
                        AssertHome(view.Home, count);

                        // A plain member no pair reaches was never mapped again, so a parameter the
                        // constructor drops leaves it unset, as in 2.6.0.
                        Assert.Null(view.Name);
                        break;
                    }

                case "three, all stored":
                    {
                        var view = MapOne<CmtThreeAllStored>(mapper, source, entry);
                        AssertChild(view.Child, rule, count, mapsChild);
                        AssertHome(view.Home, count);
                        Assert.Equal("n", view.Name);
                        break;
                    }

                case "three, none stored":
                    {
                        var view = MapOne<CmtThreeNoneStored>(mapper, source, entry);
                        AssertChild(view.Child, rule, count, mapsChild);
                        AssertHome(view.Home, count);
                        Assert.Null(view.Name);
                        break;
                    }

                case "write-only member":
                    {
                        // 2.6.0 wrote it through the routed pass. Comparing it with what the
                        // constructor was passed needs a getter, and building that read threw.
                        var held = MapOne<CmtWriteOnly>(mapper, source, entry).Held;
                        Assert.Equal("kid", held?.Name);
                        Assert.Null(held!.Password);
                        Assert.Equal(1, count.Child);
                        break;
                    }

                case "self-containing collection":
                    {
                        // 2.6.0 cleared the source's list and returned none. Mapped while the
                        // constructor was given its argument, before the copy was recorded, the
                        // element was copied again down to MaxDepth.
                        var loop = new CmtLoop(new List<CmtLoop>()) { Name = "root", Secret = "pw" };
                        loop.Children.Add(loop);
                        var copy = entry switch
                        {
                            "Map<T>" => mapper.Map<CmtLoop>(loop)!,
                            "Map<S,D>" => mapper.Map<CmtLoop, CmtLoop>(loop)!,
                            _ => mapper.Map<List<CmtLoop>, List<CmtLoop>>(new List<CmtLoop> { loop })![0],
                        };

                        Assert.NotSame(loop, copy);
                        Assert.Null(copy.Secret);
                        Assert.Same(copy, Assert.Single(copy.Children));
                        Assert.Same(loop, Assert.Single(loop.Children));
                        break;
                    }

                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static void AssertHome(CmtAddrView? home, CmtCount count)
        {
            Assert.Equal("c!hook", home?.City);
            Assert.Equal(1, count.Addr);
        }

        private static void AssertChild(CmtChildView? child, string rule, CmtCount count, bool mapsChild)
        {
            Assert.Equal(ExpectedChild(rule), child?.Name);
            if (child != null) Assert.Null(child.Password);
            Assert.Equal(mapsChild ? 1 : 0, count.Child);
        }
    }
}
