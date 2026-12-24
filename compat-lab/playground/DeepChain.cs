using System.Diagnostics;
using AutoMapper;

namespace Mapsicle.Playground;

public class PropertySource { public int Id { get; set; } public PropertySource? Next { get; set; } }
public class PropertyTarget { public int Id { get; set; } public PropertyTarget? Next { get; set; } }

public class ConstructorSource(int id, ConstructorSource? next) { public int Id { get; } = id; public ConstructorSource? Next { get; } = next; }
public class ConstructorTarget(int id, ConstructorTarget? next) { public int Id { get; } = id; public ConstructorTarget? Next { get; } = next; }

public class ListSource { public int Id { get; set; } public List<ListSource> Children { get; set; } = []; }
public class ListTarget { public int Id { get; set; } public List<ListTarget> Children { get; set; } = []; }

/// <summary>Maps a chain of a given length and counts, by reading it back, how much of it arrived.</summary>
internal static class DeepChain
{
    private static readonly Lazy<IMapper> s_mapper = new(() => new MapperConfiguration(c =>
    {
        c.CreateMap<PropertySource, PropertyTarget>();
        c.CreateMap<ConstructorSource, ConstructorTarget>();
        c.CreateMap<ListSource, ListTarget>();
    }).CreateMapper());

    public static DeepResult Map(int levels, string shape)
    {
        var clock = new Stopwatch();
        try
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
            Func<int> map = shape switch
            {
                "property" => Properties(levels),
                "constructor" => Constructors(levels),
                "list" => Lists(levels),
                _ => throw new ArgumentException($"No shape is called {shape}. Take property, constructor or list.", nameof(shape)),
            };
            // So that no collection is due while the map is deep. See the nursery size in the worker script.
            GC.Collect();
            clock.Start();
            var arrived = map();
            return new DeepResult(arrived == levels, shape, levels, arrived, null, null, clock.Elapsed.TotalMilliseconds);
        }
        catch (Exception error)
        {
            return new DeepResult(false, shape, levels, null, error.GetType().FullName, ErrorText.Of(error), clock.Elapsed.TotalMilliseconds);
        }
    }

    private static Func<int> Properties(int levels)
    {
        PropertySource? source = null;
        for (var id = levels; id >= 1; id--)
            source = new PropertySource { Id = id, Next = source };
        return () => Count(s_mapper.Value.Map<PropertyTarget>(source), t => t.Id, t => t.Next);
    }

    private static Func<int> Constructors(int levels)
    {
        ConstructorSource? source = null;
        for (var id = levels; id >= 1; id--)
            source = new ConstructorSource(id, source);
        return () => Count(s_mapper.Value.Map<ConstructorTarget>(source), t => t.Id, t => t.Next);
    }

    private static Func<int> Lists(int levels)
    {
        ListSource? source = null;
        for (var id = levels; id >= 1; id--)
            source = new ListSource { Id = id, Children = source is null ? [] : [source] };
        return () => Count(s_mapper.Value.Map<ListTarget>(source), t => t.Id, t => t.Children.FirstOrDefault());
    }

    // A level counts only when its value arrived too.
    private static int Count<T>(T? first, Func<T, int> id, Func<T, T?> next) where T : class
    {
        var count = 0;
        for (var at = first; at is not null && id(at) == count + 1; at = next(at))
            count++;
        return count;
    }
}
