using System.Threading;
using Xunit;

namespace Mapsicle.Tests
{
    /// <summary>
    /// A deep acyclic chain stops short of the end of the stack instead of killing the process.
    /// </summary>
    /// <remarks>
    /// The only guard was a fixed depth of 10,000, and a 1 MB thread overflowed at about 2,200. A
    /// StackOverflowException cannot be caught, so on regression this file aborts the test host rather
    /// than failing an assertion. That is the failure it exists to catch.
    /// </remarks>
    [Collection("StaticMapperTests")]
    public class StackHeadroomTests
    {
        public class ShNode { public int Value { get; set; } public ShNode? Next { get; set; } }
        public class ShNodeDto { public int Value { get; set; } public ShNodeDto? Next { get; set; } }

        private static ShNode Chain(int length)
        {
            ShNode? head = null;
            for (var i = length - 1; i >= 0; i--) head = new ShNode { Value = i, Next = head };
            return head!;
        }

        private static int MappedLength(ShNode source, int stackBytes)
        {
            var length = 0;
            var thread = new Thread(() =>
            {
                for (var at = source.MapTo<ShNodeDto>(); at != null; at = at.Next) length++;
            }, stackBytes);
            thread.Start();
            thread.Join();
            return length;
        }

        [Fact]
        public void AChainDeeperThanTheStackStopsInsteadOfOverflowing()
        {
            Mapper.ClearCache();

            var length = MappedLength(Chain(20_000), 1024 * 1024);

            Assert.InRange(length, Mapper.MaxDepth + 1, 19_999);
        }

        [Fact]
        public void AChainTheStackCanHoldStillMapsWhole()
        {
            Mapper.ClearCache();

            Assert.Equal(500, MappedLength(Chain(500), 1024 * 1024));
        }

        public class ShBranch { public System.Collections.Generic.List<ShBranch>? Kids { get; set; } }
        public class ShBranchDto { public System.Collections.Generic.List<ShBranchDto>? Kids { get; set; } }

        private static int BranchDepth(int length, System.Func<ShBranch, ShBranchDto?> map)
        {
            var head = new ShBranch();
            for (var i = 1; i < length; i++) head = new ShBranch { Kids = new() { head } };

            var depth = 0;
            var thread = new Thread(() =>
            {
                for (var at = map(head); at != null; at = at.Kids is { Count: > 0 } ? at.Kids[0] : null) depth++;
            }, 1024 * 1024);
            thread.Start();
            thread.Join();
            return depth;
        }

        [Theory]
        [InlineData(1_000)]
        [InlineData(1_000_000)]
        public void ARaisedMaxDepthStillStopsBeforeTheStackRunsOut(int maxDepth)
        {
            Mapper.ClearCache();
            var before = Mapper.MaxDepth;
            Mapper.MaxDepth = maxDepth;
            try
            {
                Assert.InRange(MappedLength(Chain(20_000), 1024 * 1024), 33, 19_999);
                Assert.InRange(BranchDepth(20_000, x => x.MapTo<ShBranchDto>()), 33, 19_999);
            }
            finally
            {
                Mapper.MaxDepth = before;
            }
        }

        [Fact]
        public void ARaisedMaxDepthInAFactoryStillStopsBeforeTheStackRunsOut()
        {
            using var mapper = MapperFactory.Create(new MapperOptions { MaxDepth = 1_000_000 });

            Assert.InRange(BranchDepth(20_000, x => mapper.MapTo<ShBranchDto>(x)), 33, 19_999);
        }

        [Fact]
        public void ARaisedMaxDepthStillMapsAChainTheStackCanHold()
        {
            Mapper.ClearCache();
            var before = Mapper.MaxDepth;
            Mapper.MaxDepth = 1_000_000;
            try
            {
                Assert.Equal(200, MappedLength(Chain(200), 1024 * 1024));
                Assert.Equal(200, BranchDepth(200, x => x.MapTo<ShBranchDto>()));
            }
            finally
            {
                Mapper.MaxDepth = before;
            }
        }

        public struct ShCell { public System.Collections.Generic.List<ShCell>? Kids { get; set; } }
        public struct ShCellDto { public System.Collections.Generic.List<ShCellDto>? Kids { get; set; } }
        public class ShSheet { public System.Collections.Generic.List<ShCell>? Kids { get; set; } }
        public class ShSheetDto { public System.Collections.Generic.List<ShCellDto>? Kids { get; set; } }

        private static int CellDepth(int length)
        {
            Mapper.ClearCache();
            var cell = new ShCell();
            for (var i = 1; i < length; i++) cell = new ShCell { Kids = new() { cell } };
            var sheet = new ShSheet { Kids = new() { cell } };

            var depth = 0;
            var thread = new Thread(() =>
            {
                for (var at = sheet.MapTo<ShSheetDto>()!.Kids; at is { Count: > 0 }; at = at[0].Kids) depth++;
            }, 1024 * 1024);
            thread.Start();
            thread.Join();
            return depth;
        }

        [Fact]
        public void AStructThatHoldsItselfThroughAListStopsBeforeTheStackRunsOut() =>
            Assert.InRange(CellDepth(100_000), 33, 99_999);

        [Fact]
        public void AStructThatHoldsItselfThroughAListStillMapsWholePastMaxDepth() =>
            Assert.Equal(200, CellDepth(200));

        public class ShUnit { public string? Name { get; set; } }
        public class ShUnitDto { public string? Name { get; set; } }
        public class ShLine { public ShUnit? Unit { get; set; } }
        public class ShLineDto { public ShUnitDto? Unit { get; set; } }
        public class ShOrder { public System.Collections.Generic.List<ShLine>? Lines { get; set; } public ShOrder? Next { get; set; } }
        public class ShOrderDto { public System.Collections.Generic.List<ShLineDto>? Lines { get; set; } public ShOrderDto? Next { get; set; } }

        [Fact]
        public void AListRefusedAtMaxDepthKeepsItsLength()
        {
            Mapper.ClearCache();
            ShOrder? head = null;
            for (var i = 0; i < 40; i++)
            {
                head = new ShOrder { Next = head, Lines = new() { new() { Unit = new() }, new() { Unit = new() }, new() { Unit = new() } } };
            }

            var orders = 0;
            for (var at = head!.MapTo<ShOrderDto>(); at != null; at = at.Next)
            {
                orders++;
                Assert.Equal(3, at.Lines!.Count);
                if (orders == 40) Assert.All(at.Lines, Assert.Null);
            }

            Assert.Equal(40, orders);
        }

        public struct ShMoney
        {
            public decimal Amount { get; set; }
            public ShMoney Negated => new() { Amount = -Amount };
            public ShMoney? Previous => null;
        }
        public class ShMoneyDto { public decimal Amount { get; set; } }
        public class ShPriced { public ShMoney Price { get; set; } }
        public class ShPricedDto { public ShMoneyDto? Price { get; set; } }
        public class ShCart { public System.Collections.Generic.List<ShPriced>? Lines { get; set; } public ShCart? Next { get; set; } }
        public class ShCartDto { public System.Collections.Generic.List<ShPricedDto>? Lines { get; set; } public ShCartDto? Next { get; set; } }
        public class ShSheetLine { public ShCell Cell { get; set; } }
        public class ShSheetLineDto { public ShSheetDto? Cell { get; set; } }
        public class ShBook { public System.Collections.Generic.List<ShSheetLine>? Lines { get; set; } public ShBook? Next { get; set; } }
        public class ShBookDto { public System.Collections.Generic.List<ShSheetLineDto>? Lines { get; set; } public ShBookDto? Next { get; set; } }

        // Counting the holder of such a struct turned the lists past MaxDepth into nulls.
        [Fact]
        public void AListOfAHolderOfASelfTypedStructStillMapsPastMaxDepth()
        {
            Mapper.ClearCache();
            ShCart? cart = null;
            ShBook? book = null;
            for (var i = 0; i < 100; i++)
            {
                cart = new ShCart { Next = cart, Lines = new() { new() { Price = new() { Amount = 5 } }, new() { Price = new() { Amount = 5 } } } };
                book = new ShBook { Next = book, Lines = new() { new() { Cell = new() { Kids = new() { new() } } } } };
            }

            var levels = 0;
            for (var at = cart!.MapTo<ShCartDto>(); at != null; at = at.Next, levels++)
            {
                Assert.Equal(2, at.Lines!.Count);
                Assert.All(at.Lines, line => Assert.Equal(5, line.Price!.Amount));
            }
            for (var at = book!.MapTo<ShBookDto>(); at != null; at = at.Next, levels++)
            {
                Assert.Single(at.Lines!);
                Assert.Single(at.Lines![0].Cell!.Kids!);
            }

            Assert.Equal(200, levels);
        }
    }
}
