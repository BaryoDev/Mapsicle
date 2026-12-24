using System.Dynamic;
using AutoMapper;
using Xunit;

namespace Mapsicle.Compat.Tests;

/// <summary>
/// A graph 30,000 levels deep, along every path a map can recurse through. AutoMapper 14 ends the
/// process on each of these unless MaxDepth is set, so a regression here shows up as a test host
/// that crashed and not as a failed assertion.
/// </summary>
public class DeepGraphTests
{
    private const int Depth = 30_000;

    public class Node
    {
        public int Value { get; set; }
        public Node? Next { get; set; }
    }

    public class NodeDto
    {
        public int Value { get; set; }
        public NodeDto? Next { get; set; }
    }

    public class BaseNode
    {
        public int Value { get; set; }
        public BaseNode? Next { get; set; }
    }

    public class DerivedNode : BaseNode
    {
        public string? Extra { get; set; }
    }

    public class BaseNodeDto
    {
        public int Value { get; set; }
        public BaseNodeDto? Next { get; set; }
    }

    public class DerivedNodeDto : BaseNodeDto
    {
        public string? Extra { get; set; }
    }

    public record NodeRecord(int Value, NodeRecord? Next);

    public class Tree
    {
        public int Value { get; set; }
        public List<Tree> Children { get; set; } = [];
    }

    public class TreeDto
    {
        public int Value { get; set; }
        public List<TreeDto> Children { get; set; } = [];
    }

    public class ArrayTreeDto
    {
        public int Value { get; set; }
        public ArrayTreeDto[] Children { get; set; } = [];
    }

    public class ByName
    {
        public int Value { get; set; }
        public Dictionary<string, ByName> Children { get; set; } = [];
    }

    public class ByNameDto
    {
        public int Value { get; set; }
        public Dictionary<string, ByNameDto> Children { get; set; } = [];
    }

    public class Generic<T>
    {
        public T? Value { get; set; }
        public Generic<T>? Next { get; set; }
    }

    public class GenericDto<T>
    {
        public T? Value { get; set; }
        public GenericDto<T>? Next { get; set; }
    }

    public struct Wrapper
    {
        public Node? Inner { get; set; }
    }

    public struct WrapperDto
    {
        public Holder? Inner { get; set; }
    }

    public class Holder
    {
        public int Value { get; set; }
        public Holder? Next { get; set; }
    }

    public class Outer : List<Inner>
    {
    }

    public class Inner : List<Outer>
    {
    }

    public class OuterDto : List<InnerDto>
    {
    }

    public class InnerDto : List<OuterDto>
    {
    }

    private class NextResolver : IValueResolver<Node, NodeDto, NodeDto?>
    {
        public NodeDto? Resolve(Node source, NodeDto destination, NodeDto? destMember, ResolutionContext context) =>
            source.Next == null ? null : context.Mapper.Map<NodeDto>(source.Next);
    }

    private class NodeConverter : ITypeConverter<Node, NodeDto>
    {
        public NodeDto Convert(Node source, NodeDto destination, ResolutionContext context) =>
            new() { Value = source.Value, Next = source.Next == null ? null : context.Mapper.Map<Node, NodeDto>(source.Next) };
    }

    /// <summary>A way through a deep graph: maps it, and says how many levels came out in order.</summary>
    public record Path(Action<IMapperConfigurationExpression> Configure, Func<IMapper, int, int> LevelsMapped);

    private static readonly Dictionary<string, Path> Paths = new()
    {
        ["property"] = new(cfg => cfg.CreateMap<Node, NodeDto>(), (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["constructor parameter"] = new(cfg => cfg.CreateMap<Node, NodeRecord>(),
            (mapper, depth) => Levels(mapper.Map<NodeRecord>(Nodes(depth)), node => node.Next, node => node.Value)),
        ["list"] = new(cfg => cfg.CreateMap<Tree, TreeDto>(),
            (mapper, depth) => Levels(mapper.Map<TreeDto>(Trees(depth)), node => node.Children.SingleOrDefault(), node => node.Value)),
        ["array"] = new(cfg => cfg.CreateMap<Tree, ArrayTreeDto>(),
            (mapper, depth) => Levels(mapper.Map<ArrayTreeDto>(Trees(depth)), node => node.Children.SingleOrDefault(), node => node.Value)),
        ["dictionary"] = new(cfg => cfg.CreateMap<ByName, ByNameDto>(),
            (mapper, depth) => Levels(mapper.Map<ByNameDto>(Named(depth)), node => node.Children.Values.SingleOrDefault(), node => node.Value)),
        ["existing destination"] = new(cfg => cfg.CreateMap<Node, NodeDto>(),
            (mapper, depth) => Count(mapper.Map(Nodes(depth), Chain<NodeDto>(depth, (_, next) => new() { Value = -1, Next = next })))),
        ["existing destination, wanted"] = new(cfg => cfg.CreateMap<Node, NodeDto>().ForMember(d => d.Next, o => o.UseDestinationValue()),
            (mapper, depth) => Count(mapper.Map(Nodes(depth), Chain<NodeDto>(depth, (_, next) => new() { Value = -1, Next = next })))),
        ["resolver"] = new(cfg => cfg.CreateMap<Node, NodeDto>().ForMember(d => d.Next, o => o.MapFrom(new NextResolver())),
            (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["context.Mapper in MapFrom"] = new(
            cfg => cfg.CreateMap<Node, NodeDto>().ForMember(d => d.Next, o => o.MapFrom((s, _, _, context) => context.Mapper.Map<NodeDto>(s.Next))),
            (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["converter class"] = new(cfg => cfg.CreateMap<Node, NodeDto>().ConvertUsing(new NodeConverter()), (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["converter function"] = new(
            cfg => cfg.CreateMap<Node, NodeDto>().ConvertUsing((s, _, context) => new() { Value = s.Value, Next = context.Mapper.Map<NodeDto>(s.Next) }),
            (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["constructor function"] = new(
            cfg => cfg.CreateMap<Node, NodeDto>().ConstructUsing((s, context) => new() { Next = context.Mapper.Map<NodeDto>(s.Next) }).ForMember(d => d.Next, o => o.Ignore()),
            (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["after map"] = new(
            cfg => cfg.CreateMap<Node, NodeDto>().ForMember(d => d.Next, o => o.Ignore()).AfterMap((s, d, context) => d.Next = context.Mapper.Map<NodeDto>(s.Next)),
            (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["included derived map"] = new(cfg =>
        {
            cfg.CreateMap<BaseNode, BaseNodeDto>().Include<DerivedNode, DerivedNodeDto>();
            cfg.CreateMap<DerivedNode, DerivedNodeDto>();
        }, (mapper, depth) => Levels(mapper.Map<BaseNodeDto>(DerivedNodes(depth)), node => (DerivedNodeDto?)node.Next, node => node.Value)),
        ["all derived maps"] = new(cfg =>
        {
            cfg.CreateMap<BaseNode, BaseNodeDto>().IncludeAllDerived();
            cfg.CreateMap<DerivedNode, DerivedNodeDto>();
        }, (mapper, depth) => Levels(mapper.Map<BaseNodeDto>(DerivedNodes(depth)), node => (DerivedNodeDto?)node.Next, node => node.Value)),
        ["open generic"] = new(cfg => cfg.CreateMap(typeof(Generic<>), typeof(GenericDto<>)),
            (mapper, depth) => Levels(mapper.Map<GenericDto<int>>(Chain<Generic<int>>(depth, (value, next) => new() { Value = value, Next = next })), node => node.Next, node => node.Value)),
        ["non generic call"] = new(cfg => cfg.CreateMap(typeof(Node), typeof(NodeDto)),
            (mapper, depth) => Count((NodeDto)mapper.Map(Nodes(depth), typeof(Node), typeof(NodeDto)))),
        ["preserved references"] = new(cfg => cfg.CreateMap<Node, NodeDto>().PreserveReferences(), (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth)))),
        ["struct on the way"] = new(cfg =>
        {
            cfg.CreateMap<Wrapper, WrapperDto>();
            cfg.CreateMap<Node, Holder>();
        }, (mapper, depth) => Levels(mapper.Map<WrapperDto>(new Wrapper { Inner = Nodes(depth) }).Inner, node => node.Next, node => node.Value)),
        ["lists of each other"] = new(_ => { },
            (mapper, depth) => Levels(mapper.Map<OuterDto>(Lists(depth)), node => node.SingleOrDefault()?.Single(), _ => 0, check: false)),
        ["options"] = new(cfg => cfg.CreateMap<Node, NodeDto>(), (mapper, depth) => Count(mapper.Map<NodeDto>(Nodes(depth), options => options.Items["key"] = 1))),
        ["dictionary of objects"] = new(_ => { }, (mapper, depth) => Count(mapper.Map<NodeDto>(Bags(depth)))),
        ["dynamic"] = new(_ => { }, (mapper, depth) => Count(mapper.Map<NodeDto>((object)Dynamics(depth)))),
    };

    public static TheoryData<string> PathNames => [.. Paths.Keys];

    [Theory]
    [MemberData(nameof(PathNames))]
    public void SmallStackThrowsAnExceptionThatCanBeCaught(string path)
    {
        var error = Assert.Throws<MappingTooDeepException>(() => Map(path, Depth, OnStack.Small));

        Assert.Contains("too deep for this thread's stack", error.Message);
        Assert.Contains("MaxDepth", error.Message);
        Assert.Contains("larger stack", error.Message);
    }

    // One throw went past every level, which took a second on .NET 8 for a chain on an 8 MB stack.
    [Theory]
    [MemberData(nameof(PathNames))]
    public void TheErrorComesOutOfADeepGraphInShortStretches(string path)
    {
        var mapper = new MapperConfiguration(Paths[path].Configure).CreateMapper();

        // Deep enough for 8 MB: a thread can be given a finished one's larger stack.
        var (error, all, longest) = OnStack.Run(2 * 1024 * 1024, () => ThrowLength.Of(() => Paths[path].LevelsMapped(mapper, 4 * Depth)));

        Assert.IsType<MappingTooDeepException>(error);
        Assert.True(all > 2_000, $"only {all:N0} frames deep");
        Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
    }

    // A resolver holding the mapper itself starts each level at the top instead of inside the map above.
    [Fact]
    public void TheErrorComesOutInShortStretchesThroughAResolverThatHoldsTheMapper()
    {
        IMapper mapper = null!;
        mapper = new MapperConfiguration(cfg => cfg.CreateMap<Node, NodeDto>()
            .ForMember(d => d.Next, o => o.MapFrom((s, _) => mapper.Map<NodeDto>(s.Next)))).CreateMapper();

        var (error, all, longest) = OnStack.Run(2 * 1024 * 1024, () => ThrowLength.Of(() => mapper.Map<NodeDto>(Nodes(4 * Depth))));

        Assert.IsType<MappingTooDeepException>(error);
        Assert.True(all > 2_000, $"only {all:N0} frames deep");
        Assert.True(longest * 3 < all, $"one throw went past {longest:N0} of {all:N0} frames");
    }

    /// <summary>The message blamed the graph and advised a larger stack, for a source with one level.</summary>
    [Fact]
    public void AConverterThatAsksForItsOwnMapIsNamedAsAPossibleCause()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<List<Node>, List<NodeDto>>()
            .ConvertUsing((source, _, context) => context.Mapper.Map<List<NodeDto>>(source))).CreateMapper();

        var error = Assert.Throws<MappingTooDeepException>(() => OnStack.Run(OnStack.Small, () => mapper.Map<List<NodeDto>>(new List<Node> { new() }).Count));

        Assert.Contains("a converter or resolver that asks for the map it is part of", error.Message);
    }

    [Theory]
    [MemberData(nameof(PathNames))]
    public void DefaultStackMapsEverythingOrThrows(string path)
    {
        var levels = 0;
        var error = Record.Exception(() => levels = Map(path, Depth, OnStack.Default));

        if (error == null)
        {
            Assert.Equal(Depth, levels);
        }
        else
        {
            Assert.IsType<MappingTooDeepException>(error);
        }
    }

    [Theory]
    [MemberData(nameof(PathNames))]
    public void BigStackMapsEveryLevel(string path) => Assert.Equal(Depth, Map(path, Depth, OnStack.Big));

    [Theory]
    [MemberData(nameof(PathNames))]
    public void OrdinaryDepthMapsOnASmallStack(string path) => Assert.Equal(50, Map(path, 50, OnStack.Small));

    [Theory]
    [MemberData(nameof(PathNames))]
    public void TheMapperStillWorksAfterRefusingAGraph(string path)
    {
        var mapper = new MapperConfiguration(Paths[path].Configure).CreateMapper();

        Assert.Throws<MappingTooDeepException>(() => OnStack.Run(OnStack.Small, () => Paths[path].LevelsMapped(mapper, Depth)));

        Assert.Equal(20, Paths[path].LevelsMapped(mapper, 20));
    }

    // Printed on the stack that was too small for the map, because that is where a handler prints it.
    [Theory]
    [MemberData(nameof(PathNames))]
    public void TheExceptionPrintsShort(string path)
    {
        var mapper = new MapperConfiguration(Paths[path].Configure).CreateMapper();

        foreach (var stack in new[] { OnStack.Small, OnStack.Default })
        {
            var text = OnStack.Run(stack, () => Record.Exception(() => Paths[path].LevelsMapped(mapper, 200_000))?.ToString());

            Assert.Contains(nameof(MappingTooDeepException), text);
            Assert.Contains(nameof(DeepGraphTests), text);
            Assert.True(text!.Length < 20_000, $"{text.Length:N0} characters");
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(1_000)]
    [InlineData(20_000)]
    public void AnErrorFromBelowPrintsShortAndIsWrappedAFewTimes(int depth)
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Node, NodeDto>()
            .ForMember(d => d.Value, o => o.MapFrom((s, _) => s.Next == null ? throw new FormatException("the last one") : s.Value))).CreateMapper();

        var error = OnStack.Run(OnStack.Big, () => Record.Exception(() => mapper.Map<NodeDto>(Nodes(depth))));

        var wrappers = 0;
        for (var current = error; current is AutoMapperMappingException; current = current.InnerException)
        {
            wrappers++;
        }
        Assert.Equal(Math.Min(depth, 32), wrappers);
        var text = error!.ToString();
        Assert.Contains("the last one", text);
        Assert.Contains(nameof(AnErrorFromBelowPrintsShortAndIsWrappedAFewTimes), text);
        Assert.True(text.Length < 100_000, $"{text.Length:N0} characters");
    }

    [Fact]
    public void AMapsicleCallInsideAResolverStopsTheMapWithItsOwnException()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Node, NodeDto>()
            .ForMember(d => d.Next, o => o.MapFrom((s, _) => s.Next!.MapTo<NodeDto>()))).CreateMapper();

        var error = Record.Exception(() => OnStack.Run(OnStack.Small, () => mapper.Map<NodeDto>(Nodes(Depth))));

        Assert.Equal("Mapsicle.GraphTooDeepException", error?.GetType().FullName);
        Assert.Equal(50, OnStack.Run(OnStack.Small, () => Count(mapper.Map<NodeDto>(Nodes(50)))));
    }

    [Fact]
    public void MaxDepthStopsWhereItSaysInsteadOfThrowing()
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Node, NodeDto>().MaxDepth(5)).CreateMapper();

        Assert.Equal(5, OnStack.Run(OnStack.Small, () => Count(mapper.Map<NodeDto>(Nodes(Depth)))));
    }

    [Theory]
    [InlineData(OnStack.Small)]
    [InlineData(OnStack.Default)]
    [InlineData(OnStack.Big)]
    public void AnErrorAtTheBottomOfADeepGraphArrives(int stack)
    {
        var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Node, NodeDto>()
            .ForMember(d => d.Value, o => o.MapFrom((s, _) => s.Next == null ? throw new FormatException("the last one") : s.Value))).CreateMapper();

        foreach (var depth in new[] { 1, 10, 100, 1_000, 5_000, 20_000 })
        {
            var error = Assert.IsAssignableFrom<AutoMapperMappingException>(Record.Exception(() => OnStack.Run(stack, () => mapper.Map<NodeDto>(Nodes(depth)))));

            var innermost = error.GetBaseException();
            if (innermost is not MappingTooDeepException)
            {
                Assert.Equal("the last one", Assert.IsType<FormatException>(innermost).Message);
            }
            else
            {
                Assert.True(depth > 100 && stack != OnStack.Big, $"{depth} levels should fit");
            }
        }
    }

    private static int Map(string path, int depth, int stack)
    {
        var mapper = new MapperConfiguration(Paths[path].Configure).CreateMapper();
        return OnStack.Run(stack, () => Paths[path].LevelsMapped(mapper, depth));
    }

    private static T Chain<T>(int depth, Func<int, T?, T> link) where T : class
    {
        T? next = null;
        for (var value = depth - 1; value >= 0; value--)
        {
            next = link(value, next);
        }
        return next!;
    }

    private static Node Nodes(int depth) => Chain<Node>(depth, (value, next) => new() { Value = value, Next = next });
    private static DerivedNode DerivedNodes(int depth) => Chain<DerivedNode>(depth, (value, next) => new() { Value = value, Next = next });
    private static Tree Trees(int depth) => Chain<Tree>(depth, (value, next) => new() { Value = value, Children = next == null ? [] : [next] });
    private static ByName Named(int depth) => Chain<ByName>(depth, (value, next) => new() { Value = value, Children = next == null ? [] : new() { ["child"] = next } });
    private static Outer Lists(int depth) => Chain<Outer>(depth, (_, next) => next == null ? [] : [[next]]);
    private static Dictionary<string, object?> Bags(int depth) => Chain<Dictionary<string, object?>>(depth, (value, next) => new() { ["Value"] = value, ["Next"] = next });

    private static ExpandoObject Dynamics(int depth) => Chain<ExpandoObject>(depth, (value, next) =>
    {
        IDictionary<string, object?> bag = new ExpandoObject();
        bag["Value"] = value;
        bag["Next"] = next;
        return (ExpandoObject)bag;
    });

    private static int Count(NodeDto? node) => Levels(node, current => current.Next, current => current.Value);

    private static int Levels<T>(T? node, Func<T, T?> next, Func<T, int> value, bool check = true) where T : class
    {
        var levels = 0;
        for (; node != null; node = next(node), levels++)
        {
            if (check)
            {
                Assert.Equal(levels, value(node));
            }
        }
        return levels;
    }
}
