using System.Collections.Generic;
using System.Linq;
using Mapsicle.Fluent;
using Xunit;

namespace Mapsicle.Fluent.Tests
{
    /// <summary>
    /// A destination with no parameterless constructor, such as a positional record, was built
    /// whole by the core with every nested member mapped by convention, and then the members the
    /// configuration reaches were mapped again through the fluent mapper. Each level of a chain
    /// of records built everything below it twice and threw one away: 400 levels read one source
    /// property 80,600 times.
    /// </summary>
    public class RecordDestinationTests
    {
        public sealed class RdReads
        {
            public int Count;
        }

        public class RdOwner
        {
            public RdReads? Reads;
            private string _name = "";

            public string Name
            {
                get
                {
                    if (Reads != null) Reads.Count++;
                    return _name;
                }
                set => _name = value;
            }

            public string? Password { get; set; }
        }

        public class RdOwnerView
        {
            public string Name { get; set; } = "";
            public string? Password { get; set; }
        }

        public class RdLink
        {
            public RdOwner? Owner { get; set; }
            public RdLink? Next { get; set; }
        }

        public record RdLinkView(RdOwnerView? Owner, RdLinkView? Next);

        public class RdLine
        {
            public int Qty { get; set; }
            public RdOwner? Owner { get; set; }
        }

        public class RdOrder
        {
            public int Id { get; set; }
            public List<RdLine> Lines { get; set; } = new();
        }

        public record RdLineView(int Qty, RdOwnerView Owner);

        public record RdOrderView(int Id, List<RdLineView> Lines);

        public class RdSignup
        {
            public RdOwner? Owner { get; set; }
            public bool IsAdmin { get; set; }
        }

        public record RdAccount(RdOwnerView? Owner, [property: IgnoreMap] bool IsAdmin);

        private static IMapper PasswordIgnored() =>
            new MapperConfiguration(c => c.CreateMap<RdOwner, RdOwnerView>().ForMember(d => d.Password, o => o.Ignore()))
                .CreateMapper();

        private static RdLink Chain(int length, RdOwner owner)
        {
            RdLink? head = null;
            for (var i = 0; i < length; i++) head = new RdLink { Owner = owner, Next = head };
            return head!;
        }

        [Fact]
        public void AChainOfRecordsReadsEachSourceOnce()
        {
            var mapper = PasswordIgnored();
            var reads = new RdReads();
            var owner = new RdOwner { Name = "ann", Password = "hunter2", Reads = reads };

            var view = mapper.Map<RdLinkView>(Chain(50, owner));

            var levels = 0;
            for (var at = view; at != null; at = at.Next)
            {
                levels++;
                Assert.Equal("ann", at.Owner!.Name);
                Assert.Null(at.Owner.Password);
            }
            Assert.Equal(50, levels);
            Assert.Equal(50, reads.Count);
        }

        [Fact]
        public void ARecordHoldingAListOfRecordsReadsEachLineOnce()
        {
            var mapper = PasswordIgnored();
            var reads = new RdReads();
            var owner = new RdOwner { Name = "ann", Password = "hunter2", Reads = reads };
            var order = new RdOrder { Id = 7, Lines = Enumerable.Range(0, 10).Select(i => new RdLine { Qty = i, Owner = owner }).ToList() };

            var view = mapper.Map<RdOrderView>(order)!;

            Assert.Equal(7, view.Id);
            Assert.Equal(Enumerable.Range(0, 10), view.Lines.Select(l => l.Qty));
            Assert.All(view.Lines, l => Assert.Null(l.Owner.Password));
            Assert.Equal(10, reads.Count);
        }

        [Fact]
        public void AnIgnoreMapOnAConstructorParameterHoldsWhenTheFluentMapperBuildsTheRecord()
        {
            // Control: the constructor path the fluent mapper now compiles is the core's own,
            // and it still leaves out a member the destination marks [IgnoreMap].
            var mapper = PasswordIgnored();

            var account = mapper.Map<RdAccount>(new RdSignup { Owner = new RdOwner { Name = "ann", Password = "x" }, IsAdmin = true })!;

            Assert.False(account.IsAdmin);
            Assert.Equal("ann", account.Owner!.Name);
            Assert.Null(account.Owner.Password);
        }

        [Fact]
        public void ACycleInTheSourceStillStops()
        {
            // Control: the level is counted while the constructor maps its members, so a source
            // that points back at itself ends instead of recursing until the stack runs out.
            var mapper = PasswordIgnored();
            var link = new RdLink { Owner = new RdOwner { Name = "ann" } };
            link.Next = link;

            var view = mapper.Map<RdLinkView>(link);

            Assert.NotNull(view);
            var levels = 0;
            for (var at = view; at != null; at = at.Next) levels++;
            Assert.Equal(1, levels);
        }
    }
}
