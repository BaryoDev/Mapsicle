using System.Dynamic;

namespace Mapsicle.Compat.Advisories;

public class Node { public int Id { get; set; } public Node Next { get; set; } }
public class NodeDto { public int Id { get; set; } public NodeDto Next { get; set; } }

// The two proof of concept types, as the advisories print them.
public class Circular { public Circular Self { get; set; } }
public class CircularClass
{
    public CircularClass(CircularClass Next) { this.Next = Next; }
    public CircularClass Next { get; set; }
}

public class NodeClass
{
    public NodeClass(int id, NodeClass next) { Id = id; Next = next; }
    public int Id { get; }
    public NodeClass Next { get; }
}
public record NodeRecord(int Id, NodeRecord Next);

public class Branch { public int Id { get; set; } public List<Branch> Children { get; set; } }
public class BranchDto { public int Id { get; set; } public List<BranchDto> Children { get; set; } }

public class Keyed { public int Id { get; set; } public Dictionary<string, Keyed> Children { get; set; } }
public class KeyedDto { public int Id { get; set; } public Dictionary<string, KeyedDto> Children { get; set; } }

public class Animal { public int Id { get; set; } public Animal Next { get; set; } }
public class Dog : Animal { public int Bone { get; set; } }
public class AnimalDto { public int Id { get; set; } public AnimalDto Next { get; set; } }
public class DogDto : AnimalDto { public int Bone { get; set; } }

public class ObjectNode { public int Id { get; set; } public object Next { get; set; } }

public interface INode { int Id { get; } INode Next { get; } }
public class InterfaceNode : INode { public int Id { get; set; } public INode Next { get; set; } }

/// <summary>What a case builds, and how the result is read back.</summary>
/// <param name="Build">Makes a source of that many levels, without recursion.</param>
/// <param name="Count">Given the source and the result, the levels of the result that are new objects holding the right values.</param>
/// <param name="StopsAt">The level the configuration says to stop at, when stopping there is right.</param>
public sealed record Case(string Name, Func<int, object> Build, Func<object, object, int> Count, int? StopsAt = null);

public static class Cases
{
    public static readonly Case[] All =
    [
        new("CVE-2026-32933", BuildCircular, CountCircular),
        new("CVE-2026-128082", BuildCircularClass, CountCircularClass, StopsAt: 10),
        new("CVE-2026-128082-construct-using", BuildNode, CountNodeDto),
        new("CVE-2026-128081-derived-maps", BuildDog, CountDogDto, StopsAt: 10),
        new("CVE-2026-128081-object-member", BuildObjectNode, CountNodeDto),
        new("CVE-2026-128081-interface-member", BuildInterfaceNode, CountNodeDto),
        new("CVE-2026-128081-dictionary-source", BuildDictionary, CountNodeDto),
        new("CVE-2026-128081-dynamic-source", BuildExpando, CountNodeDto),
        new("CVE-2026-128081-type-converter", BuildNode, CountNodeDto),
        new("property", BuildNode, CountNodeDto),
        new("constructor-class", BuildNode, CountNodeClass),
        new("constructor-record", BuildNode, CountNodeRecord),
        new("derived-maps", BuildDog, CountDogDto),
        new("collection", BuildBranch, CountBranchDto),
        new("dictionary-member", BuildKeyed, CountKeyedDto),
        new("onto-existing", BuildNode, CountNodeDto),
        new("value-resolver", BuildNode, CountNodeDto),
        new("cycle", _ => BuildCycle(), (_, result) => ReferenceEquals(result, ((NodeDto)result).Next) ? 1 : 0),
        // A query has a fixed shape, so AutoMapper 14 expands a recursive member zero times unless told otherwise.
        new("project-to", levels => new[] { (Node)BuildNode(levels) }.AsQueryable(), CountNodeDto, StopsAt: 1),
    ];

    static object BuildNode(int levels)
    {
        Node node = null;
        for (var id = levels; id > 0; id--) node = new Node { Id = id, Next = node };
        return node;
    }

    static object BuildCycle()
    {
        var node = new Node { Id = 1 };
        node.Next = node;
        return node;
    }

    static object BuildCircular(int levels)
    {
        var root = new Circular();
        var current = root;
        for (var i = 1; i < levels; i++) current = current.Self = new Circular();
        return root;
    }

    static object BuildCircularClass(int levels)
    {
        var root = new CircularClass(null);
        var current = root;
        for (var i = 1; i < levels; i++) current = current.Next = new CircularClass(null);
        return root;
    }

    static object BuildDog(int levels)
    {
        Dog node = null;
        for (var id = levels; id > 0; id--) node = new Dog { Id = id, Bone = id, Next = node };
        return node;
    }

    static object BuildObjectNode(int levels)
    {
        ObjectNode node = null;
        for (var id = levels; id > 0; id--) node = new ObjectNode { Id = id, Next = node };
        return node;
    }

    static object BuildInterfaceNode(int levels)
    {
        InterfaceNode node = null;
        for (var id = levels; id > 0; id--) node = new InterfaceNode { Id = id, Next = node };
        return node;
    }

    static object BuildDictionary(int levels)
    {
        Dictionary<string, object> node = null;
        for (var id = levels; id > 0; id--) node = new Dictionary<string, object> { ["Id"] = id, ["Next"] = node };
        return node;
    }

    static object BuildExpando(int levels)
    {
        ExpandoObject node = null;
        for (var id = levels; id > 0; id--)
        {
            IDictionary<string, object> next = new ExpandoObject();
            next["Id"] = id;
            next["Next"] = node;
            node = (ExpandoObject)next;
        }
        return node;
    }

    static object BuildBranch(int levels)
    {
        Branch node = null;
        for (var id = levels; id > 0; id--) node = new Branch { Id = id, Children = node is null ? [] : [node] };
        return node;
    }

    static object BuildKeyed(int levels)
    {
        Keyed node = null;
        for (var id = levels; id > 0; id--) node = new Keyed { Id = id, Children = node is null ? [] : new() { ["child"] = node } };
        return node;
    }

    static int Walk<T>(object result, Func<T, int, bool> holds, Func<T, T> next) where T : class
    {
        var level = 0;
        for (var node = (T)result; node is not null && holds(node, level + 1); node = next(node)) level++;
        return level;
    }

    // Source and result have the same type here, so handing back the source's own child would look like a copy.
    static int Copied<T>(object source, object result, Func<T, T> next) where T : class
    {
        var original = (T)source;
        return Walk<T>(result, (node, _) =>
        {
            var copied = !ReferenceEquals(node, original);
            original = next(original);
            return copied;
        }, next);
    }

    static int CountNodeDto(object _, object result) => Walk<NodeDto>(result, (n, id) => n.Id == id, n => n.Next);
    static int CountCircular(object source, object result) => Copied<Circular>(source, result, n => n.Self);
    static int CountCircularClass(object source, object result) => Copied<CircularClass>(source, result, n => n.Next);
    static int CountNodeClass(object _, object result) => Walk<NodeClass>(result, (n, id) => n.Id == id, n => n.Next);
    static int CountNodeRecord(object _, object result) => Walk<NodeRecord>(result, (n, id) => n.Id == id, n => n.Next);
    static int CountDogDto(object _, object result) => Walk<AnimalDto>(result, (n, id) => n is DogDto dog && n.Id == id && dog.Bone == id, n => n.Next);
    static int CountBranchDto(object _, object result) => Walk<BranchDto>(result, (n, id) => n.Id == id, n => n.Children?.FirstOrDefault());
    static int CountKeyedDto(object _, object result) => Walk<KeyedDto>(result, (n, id) => n.Id == id, n => n.Children?.GetValueOrDefault("child"));

    /// <summary>A destination that already has every level, with values the map must replace.</summary>
    public static NodeDto ExistingNodeDto(int levels)
    {
        NodeDto node = null;
        for (var i = 0; i < levels; i++) node = new NodeDto { Id = -1, Next = node };
        return node;
    }
}
