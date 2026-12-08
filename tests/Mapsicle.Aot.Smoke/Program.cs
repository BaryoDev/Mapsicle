using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mapsicle;
using Mapsicle.Json;

[assembly: MapsicleGenerate(typeof(AotOrder), typeof(AotOrderDto))]
[assembly: MapsicleGenerate(typeof(AotShelf), typeof(AotShelfDto))]

// Published with NativeAOT in CI and run. Under JIT every one of these passed while the published
// binary threw on a declared list and returned null for an undeclared pair, so only the binary counts.
var failures = 0;

void Check(string name, Func<string?> actual, string expected)
{
    string? got;
    try { got = actual(); }
    catch (Exception e) { got = $"{e.GetType().Name}: {e.Message}"; }
    var ok = got == expected;
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {got}{(ok ? "" : $" (expected {expected})")}");
}

void Refused(string name, Func<object?> map, params string[] messageMustContain)
{
    string got;
    try { got = $"returned {map() ?? "null"}"; }
    catch (NotSupportedException e)
    {
        var missing = Array.Find(messageMustContain, part => !e.Message.Contains(part));
        got = missing is null ? "NotSupportedException" : $"NotSupportedException without \"{missing}\": {e.Message}";
    }
    catch (Exception e) { got = e.GetType().Name; }
    var ok = got == "NotSupportedException";
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}: {got}");
}

var order = new AotOrder { Id = 7, Name = "Ana" };

Check("declared typed", () => order.MapTo<AotOrder, AotOrderDto>()?.Name, "Ana");
Check("declared untyped", () => ((object)order).MapTo<AotOrderDto>()?.Name, "Ana");
Check("declared list", () => new List<AotOrder> { order, order }.MapTo<AotOrderDto>()[1].Name, "Ana");
Check("declared array", () => new[] { order }.MapTo<AotOrderDto>()[0].Name, "Ana");
Check("declared interface list member", () => new AotShelf { Orders = new List<AotOrder> { order, order } }
    .MapTo<AotShelf, AotShelfDto>()?.Orders?.Count.ToString(), "2");
Check("declared immutable list member", () => new AotShelf { Orders = new List<AotOrder> { order } }
    .MapTo<AotShelf, AotShelfDto>()?.Frozen?.Count.ToString(), "1");
Check("declared immutable list member, null source", () => new AotShelf { Orders = null! }
    .MapTo<AotShelf, AotShelfDto>()?.Frozen is null ? "null" : "not null", "null");
Check("scalar widening", () => ((object)5).MapTo<long>().ToString(), "5");
Check("typed scalar widening", () => 5.MapTo<int, long>().ToString(), "5");
Check("factory scalar widening", () => { using var f = MapperFactory.Create(); return f.MapTo<long>(5).ToString(); }, "5");

Refused("undeclared MapTo", () => new AotPet { Name = "Rex" }.MapTo<AotPetDto>(),
    "AotPet", "AotPetDto", "[assembly: MapsicleGenerate(typeof(AotPet), typeof(AotPetDto))]");
Refused("undeclared Map(existing)", () => new AotPet { Name = "Rex" }.Map(new AotPetDto()));
Refused("declared Map(existing)", () => order.Map(new AotOrderDto()));
Refused("MapperFactory", () => { using var f = MapperFactory.Create(); return f.MapTo<AotOrderDto>(order); });
Refused("declared list as object", () => ((object)new List<AotOrder> { order }).MapTo<List<AotOrderDto>>());
Refused("dictionary", () => new Dictionary<string, object?> { ["Name"] = "Rex" }.MapTo<AotPetDto>(),
    "has no generated form");

// The Json lane, which deserializes straight into the destination. The converter that skips an
// ignored constructor member was once built with MakeGenericType, which has no native code for a
// bool or an int, so these threw NotSupportedException here and nowhere else.
var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, TypeInfoResolver = AotJson.Default };
JsonElement Json(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.Clone(); }

Check("json ignored bool on a record", () => Json("{\"owner\":{\"name\":\"Ana\",\"isAdmin\":true,\"level\":9}}")
    .MapFromJsonElement<AotEnvelope>(jsonOptions)?.Owner?.ToString(), "AotOwner { Name = Ana, IsAdmin = False, Level = 1 }");
Check("json ignored int, key absent", () => Json("{\"owner\":{\"name\":\"Ana\"}}")
    .MapFromJsonElement<AotEnvelope>(jsonOptions)?.Owner?.ToString(), "AotOwner { Name = Ana, IsAdmin = False, Level = 1 }");
Check("json ignored setter", () => Json("{\"name\":\"Ana\",\"isAdmin\":true}")
    .MapFromJsonElement<AotFlags>(jsonOptions)?.IsAdmin.ToString(), "False");
Check("json member without the attribute", () => Json("{\"open\":{\"name\":\"Ana\",\"isAdmin\":true}}")
    .MapFromJsonElement<AotEnvelope>(jsonOptions)?.Open?.ToString(), "AotOpenOwner { Name = Ana, IsAdmin = True }");

Console.WriteLine(failures == 0 ? "all passed" : $"{failures} failed");
return failures == 0 ? 0 : 1;

public class AotOrder { public int Id { get; set; } public string? Name { get; set; } }
public class AotOrderDto { public int Id { get; set; } public string? Name { get; set; } }
public class AotPet { public string? Name { get; set; } }
public class AotPetDto { public string? Name { get; set; } }
public class AotShelf { public List<AotOrder> Orders { get; set; } = new(); public List<AotOrder> Frozen => Orders; }
public class AotShelfDto { public IReadOnlyList<AotOrderDto>? Orders { get; set; } public System.Collections.Immutable.ImmutableList<AotOrderDto>? Frozen { get; set; } }
public record AotOwner(string Name, [property: IgnoreMap] bool IsAdmin, [property: IgnoreMap] int Level = 1);
public record AotOpenOwner(string Name, bool IsAdmin);
public class AotEnvelope { public AotOwner? Owner { get; set; } public AotOpenOwner? Open { get; set; } }
public class AotFlags { public string? Name { get; set; } [IgnoreMap] public bool IsAdmin { get; set; } }

[JsonSerializable(typeof(AotEnvelope))]
[JsonSerializable(typeof(AotFlags))]
public partial class AotJson : JsonSerializerContext { }
