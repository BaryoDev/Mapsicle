using AutoMapper;

// The shape in the published advisory GHSA-rvv3-g6hj-g44x: a type with a member of its own type.
// AutoMapper 14 ends the whole process on this, and no try/catch can stop that.
var mapper = new MapperConfiguration(cfg => cfg.CreateMap<Circular, Circular>()).CreateMapper();

var root = new Circular();
var at = root;
for (var i = 1; i < 30_000; i++)
    at = at.Self = new Circular();

try
{
    var copy = mapper.Map<Circular>(root);
    var levels = 0;
    for (var c = copy; c != null; c = c.Self)
        levels++;
    Console.WriteLine($"Mapped {levels} of 30000 levels");
}
catch (Exception error)
{
    Console.WriteLine($"Caught {error.GetType().Name}");
}

Console.WriteLine("Still running");

class Circular { public Circular Self { get; set; } }
