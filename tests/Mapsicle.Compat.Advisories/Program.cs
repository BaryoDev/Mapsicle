using System.Reflection;
using System.Text.Json;
using Mapsicle.Compat.Advisories;

// One case per process, because the thing being measured may end the process.
//
//   list                                  the case names
//   overflow                              ends the process, to prove that a caller of this program sees that
//   <case> <levels> <stack KB, 0 = main>  one JSON line per phase; the last one is the result

if (args is ["list"])
{
    foreach (var each in Cases.All) Console.WriteLine(each.Name);
    return 0;
}
if (args is ["overflow"])
{
    Say(new { phase = "map" });
    return Overflow(1);
}
if (args.Length != 3)
{
    Console.Error.WriteLine("usage: <case> <levels> <stack KB>");
    return 64;
}

var chosen = Cases.All.Single(c => c.Name == args[0]);
var levels = int.Parse(args[1]);
var stack = int.Parse(args[2]);

Say(new { phase = "configure" });
Func<object, object> map;
try
{
    map = Library.For(levels).GetValueOrDefault(chosen.Name)?.Invoke();
}
catch (Exception error)
{
    Say(new { phase = "done", outcome = "threw", during = "configure", exception = Chain(error), message = Line(error) });
    return 0;
}
if (map is null)
{
    Say(new { phase = "done", outcome = "not-supported" });
    return 0;
}

Say(new { phase = "build" });
var source = chosen.Build(levels);
object result = null;
Exception thrown = null;

Say(new { phase = "map" });
void Run()
{
    try { result = map(source); }
    catch (Exception error) { thrown = error; }
}
if (stack == 0)
{
    Run();
}
else
{
    var thread = new Thread(Run, stack * 1024);
    thread.Start();
    thread.Join();
}

if (thrown is not null)
{
    Say(new { phase = "done", outcome = "threw", during = "map", exception = Chain(thrown), message = Line(thrown) });
    return 0;
}
Say(new { phase = "count" });
var found = chosen.Count(source, result);
var wanted = chosen.Name == "cycle" ? 1 : levels;
Say(new { phase = "done", outcome = found == wanted ? "all-data" : "lost-data", levels = wanted, found, stopsAt = chosen.StopsAt });
return 0;

static int Overflow(int depth) => Overflow(depth + 1) + depth;

static void Say(object line)
{
    Console.WriteLine(JsonSerializer.Serialize(line));
    Console.Out.Flush();
}

// Outermost, then innermost when they differ. A mapping exception per level can nest thousands deep.
static string[] Chain(Exception error)
{
    var inner = error;
    while (inner.InnerException is not null) inner = inner.InnerException;
    return ReferenceEquals(inner, error) ? [error.GetType().FullName] : [error.GetType().FullName, inner.GetType().FullName];
}

static string Line(Exception error)
{
    while (error is TargetInvocationException or AggregateException && error.InnerException is not null) error = error.InnerException;
    var text = error.Message.ReplaceLineEndings(" ").Trim();
    return text.Length > 200 ? text[..200] : text;
}
