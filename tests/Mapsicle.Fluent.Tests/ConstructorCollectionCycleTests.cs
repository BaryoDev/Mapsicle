using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// A collection given to a constructor, through a pair onto the same type, that leads back to
    /// an object still being constructed.
    /// </summary>
    /// <remarks>
    /// The copy of an object is recorded only once its constructor returns, so an element that
    /// led back to it found no copy and started another, down to MaxDepth. A list that held its
    /// owner k times made k to the MaxDepth copies, and 2.6.0 copied the ignored member into every
    /// level below the first. Such an element is now null, as a back-reference is elsewhere, and
    /// each object is constructed once. A record, whose collection has a setter, holds the copy
    /// there instead, as it did in 2.6.0.
    /// </remarks>
    public class ConstructorCollectionCycleTests
    {
        public class CcList
        {
            public static int Made;

            public CcList(List<CcList> children)
            {
                Made++;
                Children = children;
            }

            public List<CcList> Children { get; }
            public string? Secret { get; set; }
        }

        public class CcArray
        {
            public static int Made;

            public CcArray(CcArray[] children)
            {
                Made++;
                Children = children;
            }

            public IReadOnlyList<CcArray> Children { get; }
            public string? Secret { get; set; }
        }

        public class CcReadOnly
        {
            public static int Made;

            public CcReadOnly(IReadOnlyList<CcReadOnly> children)
            {
                Made++;
                Children = children;
            }

            public IReadOnlyList<CcReadOnly> Children { get; }
            public string? Secret { get; set; }
        }

        // Keeps a read-only view of the list it was given.
        public class CcWrapped
        {
            public static int Made;

            public CcWrapped(List<CcWrapped> children)
            {
                Made++;
                Inner = children;
                Children = children.AsReadOnly();
            }

            internal List<CcWrapped> Inner { get; }
            public ReadOnlyCollection<CcWrapped> Children { get; }
            public string? Secret { get; set; }
        }

        public record CcRecordList
        {
            public static int Made;

            public CcRecordList(List<CcRecordList> children)
            {
                Made++;
                Children = children;
            }

            public List<CcRecordList> Children { get; init; }
            public string? Secret { get; set; }
        }

        public record CcRecordArray
        {
            public static int Made;

            public CcRecordArray(CcRecordArray[] children)
            {
                Made++;
                Children = children;
            }

            public CcRecordArray[] Children { get; init; }
            public string? Secret { get; set; }
        }

        public record CcRecordReadOnly
        {
            public static int Made;

            public CcRecordReadOnly(IReadOnlyList<CcRecordReadOnly> children)
            {
                Made++;
                Children = children;
            }

            public IReadOnlyList<CcRecordReadOnly> Children { get; init; }
            public string? Secret { get; set; }
        }

        public class CcRejectsNull
        {
            public static bool Building;

            public CcRejectsNull(List<CcRejectsNull> children)
            {
                if (!Building && children.Any(child => child is null)) throw new ArgumentNullException(nameof(children));
                Children = children;
            }

            public List<CcRejectsNull> Children { get; }
            public string? Secret { get; set; }
        }

        public class CcThrowsOnce
        {
            public static bool ThrowNext;

            public CcThrowsOnce(List<CcThrowsOnce> children)
            {
                if (ThrowNext)
                {
                    ThrowNext = false;
                    throw new InvalidOperationException("constructor");
                }

                Children = children;
            }

            public List<CcThrowsOnce> Children { get; }
            public string? Secret { get; set; }
        }

        public class CcHooked
        {
            public static bool ThrowNext;

            public CcHooked(List<CcHooked> children) => Children = children;

            public List<CcHooked> Children { get; }
            public string? Secret { get; set; }
        }

        public class CcChild
        {
            public string Name { get; set; } = "";
            public string? Secret { get; set; }
        }

        public class CcParent
        {
            public static bool ThrowNext;

            public CcParent(CcChild[] children)
            {
                if (ThrowNext)
                {
                    ThrowNext = false;
                    throw new InvalidOperationException("constructor");
                }

                Children = children.ToList();
            }

            public List<CcChild> Children { get; }
            public string? Secret { get; set; }
        }

        // Its hook catches a failed map of the parent, changes the source and maps it again,
        // within the same outer call.
        public class CcHolder
        {
            public CcParent? Parent { get; set; }
            public string? Secret { get; set; }
        }

        private static readonly IMapper Mapper = new MapperConfiguration(c =>
        {
            c.CreateMap<CcChild, CcChild>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcParent, CcParent>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcHolder, CcHolder>().ForMember(d => d.Secret, o => o.Ignore()).ForMember(d => d.Parent, o => o.Ignore())
                .AfterMap((s, d) =>
                {
                    try
                    {
                        d.Parent = Mapper.Map<CcParent>(s.Parent);
                    }
                    catch (InvalidOperationException)
                    {
                        s.Parent!.Children[0].Name = "new";
                        d.Parent = Mapper.Map<CcParent>(s.Parent);
                    }
                });
            c.CreateMap<CcList, CcList>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcArray, CcArray>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcReadOnly, CcReadOnly>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcWrapped, CcWrapped>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcRecordList, CcRecordList>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcRecordArray, CcRecordArray>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcRecordReadOnly, CcRecordReadOnly>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcRejectsNull, CcRejectsNull>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcThrowsOnce, CcThrowsOnce>().ForMember(d => d.Secret, o => o.Ignore());
            c.CreateMap<CcHooked, CcHooked>().ForMember(d => d.Secret, o => o.Ignore())
                .BeforeMap((s, d) =>
                {
                    if (!CcHooked.ThrowNext) return;
                    CcHooked.ThrowNext = false;
                    throw new InvalidOperationException("hook");
                });
        }).CreateMapper();

        private static readonly string[] Entries = { "Map<T>", "Map<S,D>", "list" };

        // One that holds itself, one that holds itself eight times, two that hold each other,
        // and three in a ring.
        private static readonly (string Name, int Size, int Slots)[] Shapes =
        {
            ("self", 1, 1), ("self x8", 1, 8), ("mutual", 2, 1), ("three", 3, 1),
        };

        private static readonly string[] Kinds =
        {
            "List", "array", "IReadOnlyList", "read-only view", "record List", "record array", "record IReadOnlyList",
        };

        public static IEnumerable<object[]> Cells() =>
            from kind in Kinds
            from shape in Shapes
            from entry in Entries
            select new object[] { kind, shape.Name, entry };

        public static IEnumerable<object[]> EntryCells() => Entries.Select(entry => new object[] { entry });

        public static IEnumerable<object[]> ShapeCells() =>
            from shape in Shapes
            from entry in Entries
            select new object[] { shape.Name, entry };

        [Theory]
        [MemberData(nameof(Cells))]
        public void EachObjectIsConstructedOnceAndTheRingIsCut(string kind, string shape, string entry)
        {
            switch (kind)
            {
                case "List":
                    Check(shape, entry, n => new CcList(Slots<CcList>(n)) { Secret = "pw" }, (a, i, b) => a.Children[i] = b,
                        x => x.Children, x => x.Secret, () => CcList.Made, record: false);
                    break;
                case "array":
                    Check(shape, entry, n => new CcArray(new CcArray[n]) { Secret = "pw" }, (a, i, b) => ((CcArray[])a.Children)[i] = b,
                        x => x.Children, x => x.Secret, () => CcArray.Made, record: false);
                    break;
                case "IReadOnlyList":
                    Check(shape, entry, n => new CcReadOnly(Slots<CcReadOnly>(n)) { Secret = "pw" }, (a, i, b) => ((List<CcReadOnly>)a.Children)[i] = b,
                        x => x.Children, x => x.Secret, () => CcReadOnly.Made, record: false);
                    break;
                case "read-only view":
                    Check(shape, entry, n => new CcWrapped(Slots<CcWrapped>(n)) { Secret = "pw" }, (a, i, b) => a.Inner[i] = b,
                        x => x.Children, x => x.Secret, () => CcWrapped.Made, record: false);
                    break;
                case "record List":
                    Check(shape, entry, n => new CcRecordList(Slots<CcRecordList>(n)) { Secret = "pw" }, (a, i, b) => a.Children[i] = b,
                        x => x.Children, x => x.Secret, () => CcRecordList.Made, record: true);
                    break;
                case "record array":
                    Check(shape, entry, n => new CcRecordArray(new CcRecordArray[n]) { Secret = "pw" }, (a, i, b) => a.Children[i] = b,
                        x => x.Children, x => x.Secret, () => CcRecordArray.Made, record: true);
                    break;
                case "record IReadOnlyList":
                    Check(shape, entry, n => new CcRecordReadOnly(Slots<CcRecordReadOnly>(n)) { Secret = "pw" }, (a, i, b) => ((List<CcRecordReadOnly>)a.Children)[i] = b,
                        x => x.Children, x => x.Secret, () => CcRecordReadOnly.Made, record: true);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        // The constructor is handed the null, and its own exception is what the caller sees.
        [Theory]
        [MemberData(nameof(ShapeCells))]
        public void AConstructorThatRejectsANullElementThrows(string shape, string entry)
        {
            var ring = Ring(shape, n =>
            {
                CcRejectsNull.Building = true;
                try
                {
                    return new CcRejectsNull(Slots<CcRejectsNull>(n)) { Secret = "pw" };
                }
                finally
                {
                    CcRejectsNull.Building = false;
                }
            }, (a, i, b) => a.Children[i] = b);

            Assert.Throws<ArgumentNullException>(() => Map(ring[0], entry));
        }

        [Theory]
        [MemberData(nameof(ShapeCells))]
        public void AConstructorThatThrowsLeavesNothingMarkedForTheNextMap(string shape, string entry)
        {
            var ring = Ring(shape, n => new CcThrowsOnce(Slots<CcThrowsOnce>(n)) { Secret = "pw" }, (a, i, b) => a.Children[i] = b);

            CcThrowsOnce.ThrowNext = true;
            Assert.Throws<InvalidOperationException>(() => Map(ring[0], entry));

            AssertCut(ring, Map(ring[0], entry), x => x.Children, x => x.Secret);
        }

        [Theory]
        [MemberData(nameof(ShapeCells))]
        public void AHookThatThrowsLeavesNothingMarkedForTheNextMap(string shape, string entry)
        {
            var ring = Ring(shape, n => new CcHooked(Slots<CcHooked>(n)) { Secret = "pw" }, (a, i, b) => a.Children[i] = b);

            CcHooked.ThrowNext = true;
            Assert.Throws<InvalidOperationException>(() => Map(ring[0], entry));

            AssertCut(ring, Map(ring[0], entry), x => x.Children, x => x.Secret);
        }

        // The child was copied before the parent's constructor threw. That copy was kept for the
        // rest of the call, so the retry got the child as it was before the hook changed it.
        [Theory]
        [MemberData(nameof(EntryCells))]
        public void ARetryAfterAConstructorThrowsMapsTheChildAgain(string entry)
        {
            var holder = new CcHolder { Parent = new CcParent(new[] { new CcChild { Name = "old", Secret = "pw" } }) };

            CcParent.ThrowNext = true;
            var copy = Map(holder, entry);

            var child = Assert.Single(copy.Parent!.Children);
            Assert.Equal("new", child.Name);
            Assert.Null(child.Secret);
            Assert.NotSame(holder.Parent!.Children[0], child);
        }

        // The set of objects being constructed is kept for the next call on the thread, so a warm
        // map allocates the copy and nothing more. Measured 97 B a call; 321 B when the set was
        // allocated on every call.
        [Fact]
        public void AWarmMapOfAnObjectThatHoldsItselfAllocatesOnlyTheCopy()
        {
            var ring = Ring("self", n => new CcList(Slots<CcList>(n)), (a, i, b) => a.Children[i] = b);
            for (var i = 0; i < 100; i++) Mapper.Map<CcList>(ring[0]);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) Mapper.Map<CcList>(ring[0]);
            var perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / 100;

            Assert.True(perCall <= WarmSelfMapBudget, $"A warm map allocated {perCall} B, budget {WarmSelfMapBudget} B");
        }

        private const long WarmSelfMapBudget = 160;

        private static void Check<T>(
            string shape, string entry, Func<int, T> make, Action<T, int, T> link,
            Func<T, IEnumerable<T>> children, Func<T, string?> secret, Func<int> made, bool record)
            where T : class
        {
            var ring = Ring(shape, make, link);

            var before = made();
            var copy = Map(ring[0], entry);
            Assert.Equal(ring.Length, made() - before);

            if (record)
            {
                // The collection has a setter, so it is mapped after the copy is recorded and
                // holds that copy, as in 2.6.0.
                var copies = new List<T>();
                for (var at = copy; copies.Count < ring.Length; at = children(at).First())
                {
                    Assert.DoesNotContain(ring, node => ReferenceEquals(node, at));
                    Assert.DoesNotContain(copies, seen => ReferenceEquals(seen, at));
                    Assert.Null(secret(at));
                    copies.Add(at);
                }

                for (var i = 0; i < copies.Count; i++)
                {
                    Assert.All(children(copies[i]), child => Assert.Same(copies[(i + 1) % copies.Count], child));
                }

                AssertSourceKept(ring, children, secret);
                return;
            }

            AssertCut(ring, copy, children, secret);
        }

        // Each object is copied once with the ignored member left out, and the last copy holds
        // null in every place the ring closes. The source still holds what it held.
        private static void AssertCut<T>(T[] ring, T copy, Func<T, IEnumerable<T>> children, Func<T, string?> secret)
            where T : class
        {
            T? at = copy;
            for (var level = 0; level < ring.Length - 1; level++)
            {
                Assert.NotNull(at);
                Assert.DoesNotContain(ring, node => ReferenceEquals(node, at));
                Assert.Null(secret(at!));
                at = Assert.Single(children(at!));
            }

            Assert.NotNull(at);
            Assert.DoesNotContain(ring, node => ReferenceEquals(node, at));
            Assert.Null(secret(at!));
            var last = children(at!).ToList();
            Assert.Equal(children(ring[^1]).Count(), last.Count);
            Assert.All(last, Assert.Null);

            AssertSourceKept(ring, children, secret);
        }

        private static void AssertSourceKept<T>(T[] ring, Func<T, IEnumerable<T>> children, Func<T, string?> secret)
            where T : class
        {
            for (var i = 0; i < ring.Length; i++)
            {
                Assert.NotEmpty(children(ring[i]));
                Assert.All(children(ring[i]), child => Assert.Same(ring[(i + 1) % ring.Length], child));
                Assert.Equal("pw", secret(ring[i]));
            }
        }

        private static T[] Ring<T>(string shape, Func<int, T> make, Action<T, int, T> link)
        {
            var (_, size, slots) = Shapes.Single(s => s.Name == shape);
            var ring = Enumerable.Range(0, size).Select(_ => make(slots)).ToArray();
            for (var i = 0; i < size; i++)
            {
                for (var slot = 0; slot < slots; slot++) link(ring[i], slot, ring[(i + 1) % size]);
            }

            return ring;
        }

        private static List<T> Slots<T>(int count) => Enumerable.Repeat<T>(default!, count).ToList();

        private static T Map<T>(T source, string entry)
            where T : class => entry switch
            {
                "Map<T>" => Mapper.Map<T>(source)!,
                "Map<S,D>" => Mapper.Map<T, T>(source)!,
                _ => Mapper.Map<List<T>, List<T>>(new List<T> { source })![0],
            };
    }
}
