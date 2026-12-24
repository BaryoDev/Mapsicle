using System;
using System.Collections.Generic;

namespace App
{
    public enum State { Open = 1, Paid = 2, Sent = 3 }
    public enum StateText { None = 0, Open = 1, Paid = 2, Sent = 3 }

    public class Order
    {
        public int Id { get; set; }
        public State State { get; set; }
        public string Kind { get; set; }
        public string Placed { get; set; }
        public decimal Total { get; set; }
        public Buyer Buyer { get; set; }
        public List<Line> Lines { get; set; }
    }

    public class Buyer { public string Name { get; set; } public Order Latest { get; set; } }
    public class Line { public long Amount { get; set; } public string Note { get; private set; } }

    public class OrderDto
    {
        public string Id { get; set; }
        public StateText State { get; set; }
        public State Kind { get; set; }
        public DateTime? Placed { get; set; }
        public double Total { get; set; }
        public string BuyerName { get; set; }
        public IReadOnlyList<LineDto> Lines { get; set; }
        public Guid Stamp { get; set; }
        public string Greeting { get; set; }
    }

    public class LineDto { public int Amount { get; set; } public string Note { get; set; } }

    public class BuyerDto { public string Name { get; set; } public OrderDto Latest { get; set; } }

    public class Box<T> { public T Item { get; set; } }
    public class BoxDto<T> { public T Item { get; set; } }

    public class Chain { public int Id { get; set; } public Chain Next { get; set; } }
    public class Fatal { public int Id { get; set; } }
    public class Marked { public int Id { get; set; } }

    public record Point(int X, int Y);
    public record PointDto(int X, string Y);
}
