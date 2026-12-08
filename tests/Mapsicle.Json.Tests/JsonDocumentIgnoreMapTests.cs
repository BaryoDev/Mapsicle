using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Mapsicle;
using Mapsicle.Json;
using Xunit;

namespace Mapsicle.Json.Tests
{
    public class JdIgIn { public string Name { get; set; } = ""; public bool IsAdmin { get; set; } }

    public class JdIgProfile
    {
        public string Bio { get; set; } = "";
        [IgnoreMap] public string Role { get; set; } = "user";
    }

    public class JdIgOut
    {
        public string Name { get; set; } = "";
        [IgnoreMap] public bool IsAdmin { get; set; }
        public JdIgProfile? Profile { get; set; }
    }

    public record JdIgOwner(string Name, [property: IgnoreMap] bool IsAdmin);
    public record JdIgOpenOwner(string Name, bool IsAdmin);
    public record JdIgDefaulted(string Name, [property: IgnoreMap] string Role = "user", [property: IgnoreMap] bool Locked = true);
    public record JdIgNullable(string Name, [property: IgnoreMap] bool? IsAdmin);
    public record struct JdIgStruct(string Name, [property: IgnoreMap] bool IsAdmin);

    public class JdIgEnvelope
    {
        public JdIgOwner? Owner { get; set; }
        public JdIgOpenOwner? Open { get; set; }
        public JdIgDefaulted? Defaulted { get; set; }
        public JdIgNullable? Nullable { get; set; }
        public List<JdIgOwner> Members { get; set; } = new();
    }

    // The only way a constructor bound type reaches the top level: MapFromJsonDocument and
    // MapFromJsonElement require a parameterless constructor, and [JsonConstructor] sends the
    // serializer to the other one.
    public class JdIgTop
    {
        public JdIgTop() { }

        [JsonConstructor]
        public JdIgTop(string name, bool isAdmin)
        {
            Name = name;
            IsAdmin = isAdmin;
        }

        public string Name { get; } = "";
        [IgnoreMap] public bool IsAdmin { get; }
    }

    public class JdIgBase { [IgnoreMap] public virtual bool IsAdmin { get; set; } }

    public class JdIgDerived : JdIgBase
    {
        public string Name { get; set; } = "";
        public override bool IsAdmin { get; set; }
    }

    // A context the System.Text.Json generator writes. On net8.0 its properties name no member.
    [JsonSerializable(typeof(JdIgOut))]
    [JsonSerializable(typeof(JdIgEnvelope))]
    [JsonSerializable(typeof(JdIgTop))]
    [JsonSerializable(typeof(JdIgDerived))]
    [JsonSerializable(typeof(JdIgUnlistedEnvelope))]
    public partial class JdIgGenerated : JsonSerializerContext
    {
    }

    public class JdIgRenamed
    {
        public string DisplayName { get; set; } = "";
        [IgnoreMap, JsonPropertyName("admin")] public bool IsAdmin { get; set; }
        [IgnoreMap] public bool IsSuperUser { get; set; }
    }

    public class JdIgRoles
    {
        public string Name { get; set; } = "";
        [IgnoreMap] public List<string> Roles { get; } = new();
        [IgnoreMap] public JdIgProfile Profile { get; } = new();
        [IgnoreMap] public List<string> Settable { get; set; } = new();
        public List<string> Open { get; } = new();
    }

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public class JdIgRolesByType
    {
        [IgnoreMap] public List<string> Roles { get; } = new();
        public List<string> Open { get; } = new();
    }

    public class JdIgRolesByMember
    {
        [IgnoreMap, JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
        public List<string> Roles { get; } = new();

        [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
        public List<string> Open { get; } = new();
    }

    public enum JdIgTier { Free, Basic, Gold }

    public struct JdIgPoint { public int X { get; set; } }

    public record JdIgKinds(
        string Name,
        [property: IgnoreMap] int Level,
        [property: IgnoreMap] JdIgTier Tier,
        [property: IgnoreMap] DateTime At,
        [property: IgnoreMap] Guid Id,
        [property: IgnoreMap] JdIgPoint Point,
        [property: IgnoreMap] int? Quota,
        [property: IgnoreMap] long Limit = 5);

    public class JdIgKindsEnvelope { public JdIgKinds? Kinds { get; set; } }

    public class JdIgHiddenBase { [IgnoreMap] public bool IsAdmin { get; set; } }

    public class JdIgOpenBase { public bool IsAdmin { get; set; } }

    public class JdIgPrivateNew : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        private new bool IsAdmin { get; set; }
        public bool Own() => IsAdmin;
    }

    public class JdIgJsonIgnoredNew : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        [JsonIgnore] public new bool IsAdmin { get; set; }
    }

    public class JdIgPrivateField : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        private new bool IsAdmin = false;
        public bool Own() => IsAdmin;
    }

    public class JdIgPublicField : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        public new bool IsAdmin;
    }

    public class JdIgPublicNew : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        public new bool IsAdmin { get; set; }
    }

    public class JdIgRenamedNew : JdIgHiddenBase
    {
        public string Name { get; set; } = "";
        [JsonPropertyName("admin2")] public new bool IsAdmin { get; set; }
    }

    public class JdIgPrivateIgnoredNew : JdIgOpenBase
    {
        public string Name { get; set; } = "";
        [IgnoreMap] private new bool IsAdmin { get; set; }
        public bool Own() => IsAdmin;
    }

    public class JdIgCaseTwin
    {
        public bool IsAdmin { get; set; }
        [IgnoreMap] private bool isAdmin { get; set; }
        public bool Own() => isAdmin;
    }

    public class JdIgRenamedOver
    {
        [JsonPropertyName("IsAdmin")] public bool Admin { get; set; }
        [JsonIgnore, IgnoreMap] public bool IsAdmin { get; set; }
    }

    public class JdIgNamedBase { [IgnoreMap, JsonPropertyName("admin")] public virtual bool IsAdmin { get; set; } }

    public class JdIgNamedOverride : JdIgNamedBase
    {
        public string Name { get; set; } = "";
        public override bool IsAdmin { get; set; }
    }

    public class JdIgOpenNamedBase { [JsonPropertyName("admin")] public virtual bool IsAdmin { get; set; } }

    public class JdIgOpenNamedOverride : JdIgOpenNamedBase
    {
        public string Name { get; set; } = "";
        public override bool IsAdmin { get; set; }
    }

    public class JdIgBag
    {
        public string Name { get; set; } = "";
        [JsonIgnore, IgnoreMap] public List<string> Roles { get; } = new();
    }

    public record JdIgUnlisted(string Name, [property: IgnoreMap] bool IsAdmin)
    {
        [JsonIgnore] public string? Legacy { get; set; }
    }

    public class JdIgUnlistedEnvelope { public JdIgUnlisted? Owner { get; set; } }

    public class JdIgWithFields
    {
        [JsonInclude] public bool Included;
        public bool Plain;
        [IgnoreMap] public bool Locked { get; set; }
    }

    public interface IJdIgNamed { string Name { get; set; } }

    [JsonDerivedType(typeof(JdIgCircle), "circle")]
    public interface IJdIgShape : IJdIgNamed { int Radius { get; set; } }

    public class JdIgCircle : IJdIgShape
    {
        public string Name { get; set; } = "";
        public int Radius { get; set; }
        [IgnoreMap] public bool IsAdmin { get; set; }
    }

    public class JdIgShapeEnvelope { public IJdIgShape? Shape { get; set; } }

    public class JdIgExtra
    {
        public string Name { get; set; } = "";
        [IgnoreMap, JsonExtensionData] public Dictionary<string, JsonElement> Extra { get; set; } = new();
    }

    public class JdIgOpenExtra
    {
        public string Name { get; set; } = "";
        [JsonExtensionData] public Dictionary<string, JsonElement> Extra { get; set; } = new();
    }

    public class JdIgNoted
    {
        public string Name { get; set; } = "";
        [IgnoreMap] public bool IsAdmin { get; set; }
        [JsonIgnore] public string? Note { get; set; }
    }

    public class JdIgScored
    {
        public string Name { get; set; } = "";

        [IgnoreMap, JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public List<int> Scores { get; set; } = new() { 7 };
    }

    public class JdIgOpenScored
    {
        public string Name { get; set; } = "";

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public List<int> Scores { get; set; } = new();
    }

    public struct JdIgSeed
    {
        public JdIgSeed() { Number = 7; }
        public int Number { get; set; }
    }

    public struct JdIgFuse
    {
        public JdIgFuse() => throw new InvalidOperationException("The parameterless constructor ran.");
        public int Number { get; set; }
    }

    public record JdIgSeeded(string Name, [property: IgnoreMap] JdIgSeed Seed);
    public record JdIgFused(string Name, [property: IgnoreMap] JdIgFuse Fuse);

    public class JdIgSeededEnvelope
    {
        public JdIgSeeded? Seeded { get; set; }
        public JdIgFused? Fused { get; set; }
    }

    [Collection("StaticMapperTests")]
    public class JsonDocumentIgnoreMapTests
    {
        private const string Body =
            "{\"name\":\"ann\",\"isAdmin\":true,\"profile\":{\"bio\":\"hi\",\"role\":\"admin\"}}";

        public JsonDocumentIgnoreMapTests() => Mapper.ClearCache();

        [Fact]
        public void Control_MapFromJson_HonoursIgnoreMap()
        {
            var dto = "{\"name\":\"ann\",\"isAdmin\":true}".MapFromJson<JdIgIn, JdIgOut>()!;
            Assert.Equal("ann", dto.Name);
            Assert.False(dto.IsAdmin);
        }

        [Fact]
        public void Control_MapFromJsonDocument_StillMapsMembersThatAreNotIgnored()
        {
            using var doc = JsonDocument.Parse(Body);
            var dto = doc.MapFromJsonDocument<JdIgOut>()!;
            Assert.Equal("ann", dto.Name);
            Assert.Equal("hi", dto.Profile!.Bio);
        }

        [Fact]
        public void MapFromJsonDocument_HonoursIgnoreMap()
        {
            using var doc = JsonDocument.Parse(Body);
            Assert.False(doc.MapFromJsonDocument<JdIgOut>()!.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMap()
        {
            using var doc = JsonDocument.Parse(Body);
            Assert.False(doc.RootElement.MapFromJsonElement<JdIgOut>()!.IsAdmin);
        }

        [Fact]
        public void MapFromJsonDocument_IgnoredNestedMemberKeepsItsInitialValue()
        {
            using var doc = JsonDocument.Parse(Body);
            Assert.Equal("user", doc.MapFromJsonDocument<JdIgOut>()!.Profile!.Role);
        }

        [Fact]
        public void MapFromJsonElement_WithCallerOptions_HonoursIgnoreMap()
        {
            using var doc = JsonDocument.Parse("{\"name\":\"ann\",\"is_admin\":true}");
            var dto = doc.RootElement.MapFromJsonElement<JdIgOut>(JsonMappingOptions.SnakeCase)!;
            Assert.Equal("ann", dto.Name);
            Assert.False(dto.IsAdmin);
        }

        // ---- A member the serializer binds through a constructor parameter ----------------------

        // Removing the setter of an [IgnoreMap] property does not stop the serializer handing the
        // payload's value to a constructor parameter of the same name, so a record's ignored
        // IsAdmin arrived true.

        private const string Hostile = "{\"name\":\"mallory\",\"isAdmin\":true,\"role\":\"admin\",\"locked\":false}";

        private static JsonElement Element(string json)
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }

        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMapOnANestedRecord()
        {
            var owner = Element("{\"owner\":" + Hostile + "}").MapFromJsonElement<JdIgEnvelope>()!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.False(owner.IsAdmin);
        }

        [Fact]
        public void MapFromJsonDocument_HonoursIgnoreMapOnANestedRecord()
        {
            using var doc = JsonDocument.Parse("{\"owner\":" + Hostile + "}");
            var owner = doc.MapFromJsonDocument<JdIgEnvelope>()!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.False(owner.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMapOnARecordInsideACollection()
        {
            var envelope = Element("{\"members\":[" + Hostile + "]}").MapFromJsonElement<JdIgEnvelope>()!;

            var member = Assert.Single(envelope.Members);
            Assert.Equal("mallory", member.Name);
            Assert.False(member.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMapOnATopLevelConstructorMember()
        {
            var top = Element(Hostile).MapFromJsonElement<JdIgTop>()!;

            Assert.Equal("mallory", top.Name);
            Assert.False(top.IsAdmin);
        }

        [Fact]
        public void MapFromJsonDocument_HonoursIgnoreMapOnATopLevelConstructorMember()
        {
            using var doc = JsonDocument.Parse(Hostile);
            var top = doc.MapFromJsonDocument<JdIgTop>()!;

            Assert.Equal("mallory", top.Name);
            Assert.False(top.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WithCallerOptions_HonoursIgnoreMapOnANestedRecord()
        {
            var owner = Element("{\"owner\":{\"name\":\"mallory\",\"is_admin\":true}}")
                .MapFromJsonElement<JdIgEnvelope>(JsonMappingOptions.SnakeCase)!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.False(owner.IsAdmin);
        }

        // What the member has when the payload does not carry it at all: the default the parameter
        // declares, where the default of the type would turn Locked = true into false.
        [Fact]
        public void MapFromJsonElement_AnIgnoredConstructorMemberKeepsTheDefaultItsParameterDeclares()
        {
            var defaulted = Element("{\"defaulted\":" + Hostile + "}").MapFromJsonElement<JdIgEnvelope>()!.Defaulted!;

            Assert.Equal("mallory", defaulted.Name);
            Assert.Equal("user", defaulted.Role);
            Assert.True(defaulted.Locked);
        }

        [Fact]
        public void MapFromJsonElement_AnIgnoredNullableConstructorMemberStaysNull()
        {
            var nullable = Element("{\"nullable\":" + Hostile + "}").MapFromJsonElement<JdIgEnvelope>()!.Nullable!;

            Assert.Equal("mallory", nullable.Name);
            Assert.Null(nullable.IsAdmin);
        }

        // An ignored member behind a setter is skipped whatever the payload holds for it. The same
        // member behind a constructor parameter was parsed first, so a string or a null for a bool
        // threw JsonException out of a member the destination had said to leave alone.
        [Theory]
        [InlineData("\"yes\"")]
        [InlineData("null")]
        [InlineData("{\"nested\":[1,2]}")]
        public void MapFromJsonElement_AnIgnoredConstructorMemberIsSkippedWhateverItHolds(string value)
        {
            var owner = Element("{\"owner\":{\"isAdmin\":" + value + ",\"name\":\"mallory\"}}")
                .MapFromJsonElement<JdIgEnvelope>()!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.False(owner.IsAdmin);
        }

        // Was never affected, pinned: without [JsonConstructor] the serializer builds a struct with
        // no arguments and fills it through the setters, which were already removed.
        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMapOnATopLevelRecordStruct()
        {
            var account = Element(Hostile).MapFromJsonElement<JdIgStruct>();

            Assert.Equal("mallory", account.Name);
            Assert.False(account.IsAdmin);
        }

        [Fact]
        public void Control_ARecordMemberWithoutIgnoreMapIsStillBound()
        {
            var open = Element("{\"open\":" + Hostile + "}").MapFromJsonElement<JdIgEnvelope>()!.Open!;

            Assert.Equal("mallory", open.Name);
            Assert.True(open.IsAdmin);
        }

        // ---- [IgnoreMap] on a virtual property the destination overrides ------------------------

        // The attribute sits on the base property. The check asked the override alone, found
        // nothing, and the payload set the member.

        [Fact]
        public void MapFromJsonElement_HonoursIgnoreMapInheritedByAnOverride()
        {
            var derived = Element(Hostile).MapFromJsonElement<JdIgDerived>()!;

            Assert.Equal("mallory", derived.Name);
            Assert.False(derived.IsAdmin);
        }

        [Fact]
        public void MapFromJsonDocument_HonoursIgnoreMapInheritedByAnOverride()
        {
            using var doc = JsonDocument.Parse(Hostile);
            var derived = doc.MapFromJsonDocument<JdIgDerived>()!;

            Assert.Equal("mallory", derived.Name);
            Assert.False(derived.IsAdmin);
        }

        // ---- Options that carry a generated context --------------------------------------------

        // The System.Text.Json 8 generator names no member for the properties it describes, and the
        // attribute was looked for on that member only. Every [IgnoreMap] member of a type served
        // by such a context was written from the payload, behind a setter and a constructor alike.
        private static JsonSerializerOptions Generated() =>
            new() { PropertyNameCaseInsensitive = true, TypeInfoResolver = JdIgGenerated.Default };

        [Fact]
        public void MapFromJsonElement_WithAGeneratedContext_HonoursIgnoreMap()
        {
            var result = Element(Body).MapFromJsonElement<JdIgOut>(Generated())!;

            Assert.Equal("ann", result.Name);
            Assert.False(result.IsAdmin);
            Assert.Equal("hi", result.Profile!.Bio);
            Assert.Equal("user", result.Profile.Role);
        }

        [Fact]
        public void MapFromJsonDocument_WithAGeneratedContext_HonoursIgnoreMap()
        {
            using var doc = JsonDocument.Parse(Body);
            var result = doc.MapFromJsonDocument<JdIgOut>(Generated())!;

            Assert.Equal("ann", result.Name);
            Assert.False(result.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WithAGeneratedContext_HonoursIgnoreMapOnANestedRecord()
        {
            var envelope = Element("{\"owner\":" + Hostile + ",\"defaulted\":" + Hostile + ",\"members\":[" + Hostile + "]}")
                .MapFromJsonElement<JdIgEnvelope>(Generated())!;

            Assert.Equal("mallory", envelope.Owner!.Name);
            Assert.False(envelope.Owner.IsAdmin);
            Assert.Equal("user", envelope.Defaulted!.Role);
            Assert.True(envelope.Defaulted.Locked);
            Assert.False(Assert.Single(envelope.Members).IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WithAGeneratedContext_HonoursIgnoreMapOnATopLevelConstructorMember()
        {
            var top = Element(Hostile).MapFromJsonElement<JdIgTop>(Generated())!;

            Assert.Equal("mallory", top.Name);
            Assert.False(top.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WithAGeneratedContext_HonoursIgnoreMapInheritedByAnOverride()
        {
            var derived = Element(Hostile).MapFromJsonElement<JdIgDerived>(Generated())!;

            Assert.Equal("mallory", derived.Name);
            Assert.False(derived.IsAdmin);
        }

        [Fact]
        public void Control_WithAGeneratedContext_AMemberWithoutIgnoreMapIsStillBound()
        {
            var open = Element("{\"open\":" + Hostile + "}").MapFromJsonElement<JdIgEnvelope>(Generated())!.Open!;

            Assert.Equal("mallory", open.Name);
            Assert.True(open.IsAdmin);
        }

        // The same condition on every framework: a contract whose properties name no member. The
        // member is then found by the name the serializer gives it.
        private static JsonSerializerOptions NamingNoMember(JsonNamingPolicy? policy) =>
            new()
            {
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = policy,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(static info =>
                {
                    foreach (var property in info.Properties) property.AttributeProvider = null;
                })
            };

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FindsTheMemberByItsJsonName()
        {
            var envelope = Element("{\"owner\":" + Hostile + ",\"open\":" + Hostile + "}")
                .MapFromJsonElement<JdIgEnvelope>(NamingNoMember(JsonNamingPolicy.CamelCase))!;

            Assert.Equal("mallory", envelope.Owner!.Name);
            Assert.False(envelope.Owner.IsAdmin);
            Assert.True(envelope.Open!.IsAdmin);
        }

        // The JSON name comes from [JsonPropertyName] first and the naming policy second.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FollowsARenameAndANamingPolicy()
        {
            var renamed = Element("{\"display_name\":\"mallory\",\"admin\":true,\"is_super_user\":true}")
                .MapFromJsonElement<JdIgRenamed>(NamingNoMember(JsonNamingPolicy.SnakeCaseLower))!;

            Assert.Equal("mallory", renamed.DisplayName);
            Assert.False(renamed.IsAdmin);
            Assert.False(renamed.IsSuperUser);
        }

        // A property a resolver adds, with no member behind it and no member of that JSON name.
        // Nothing says whether it writes an ignored member, and this one does, so the call is
        // refused instead of deserialized unchecked.
        private static JsonSerializerOptions WithAnAddedProperty() =>
            new()
            {
                PropertyNameCaseInsensitive = true,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver().WithAddedModifier(static info =>
                {
                    if (info.Type != typeof(JdIgOut)) return;

                    var added = info.CreateJsonPropertyInfo(typeof(bool), "admin");
                    added.Set = static (target, value) => ((JdIgOut)target).IsAdmin = (bool)value!;
                    info.Properties.Add(added);
                })
            };

        [Fact]
        public void MapFromJsonElement_RefusesAContractPropertyThatMatchesNoMember()
        {
            var body = Element("{\"name\":\"mallory\",\"admin\":true}");

            var refusal = Assert.Throws<InvalidOperationException>(() => body.MapFromJsonElement<JdIgOut>(WithAnAddedProperty()));

            Assert.Contains("'admin'", refusal.Message);
            Assert.Contains(nameof(JdIgOut), refusal.Message);
        }

        // Why refusing is the answer: the serializer on its own writes the ignored member here.
        [Fact]
        public void Control_TheAddedPropertyWritesTheIgnoredMemberThroughTheSerializer()
        {
            var result = JsonSerializer.Deserialize<JdIgOut>("{\"name\":\"mallory\",\"admin\":true}", WithAnAddedProperty())!;

            Assert.True(result.IsAdmin);
        }

        // ---- A member the serializer fills through its getter ----------------------------------

        // Asked to populate, the serializer reads what a get-only member already holds and adds to
        // it, and never calls a setter. Removing the setter stopped nothing, so an ignored list
        // took the payload's items. The list without the attribute is the control in each case.
        private const string Roles =
            "{\"name\":\"mallory\",\"roles\":[\"admin\"],\"profile\":{\"bio\":\"x\"},\"settable\":[\"admin\"],\"open\":[\"reader\"]}";

        [Fact]
        public void MapFromJsonElement_UnderPopulate_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
            };

            var result = Element(Roles).MapFromJsonElement<JdIgRoles>(options)!;

            Assert.Equal("mallory", result.Name);
            Assert.Empty(result.Roles);
            Assert.Equal("", result.Profile.Bio);
            Assert.Empty(result.Settable);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        [Fact]
        public void MapFromJsonDocument_UnderPopulate_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
            };

            using var doc = JsonDocument.Parse(Roles);
            var result = doc.MapFromJsonDocument<JdIgRoles>(options)!;

            Assert.Empty(result.Roles);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        [Fact]
        public void MapFromJsonElement_UnderPopulateOnTheType_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var result = Element(Roles).MapFromJsonElement<JdIgRolesByType>()!;

            Assert.Empty(result.Roles);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        [Fact]
        public void MapFromJsonElement_UnderPopulateOnTheMember_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var result = Element(Roles).MapFromJsonElement<JdIgRolesByMember>()!;

            Assert.Empty(result.Roles);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        // ---- The value an ignored constructor member is given ----------------------------------

        // One converter serves every member type and holds the value boxed, so each kind of value
        // type has to come back out of the box as itself.
        [Theory]
        [InlineData("{\"name\":\"mallory\",\"level\":9,\"tier\":2,\"at\":\"2020-01-02T00:00:00\",\"id\":\"11111111-1111-1111-1111-111111111111\",\"point\":{\"x\":5},\"quota\":7,\"limit\":9}")]
        [InlineData("{\"name\":\"mallory\"}")]
        public void MapFromJsonElement_AnIgnoredConstructorMemberOfAnyKindIsLeftAtItsDefault(string kinds)
        {
            var result = Element("{\"kinds\":" + kinds + "}").MapFromJsonElement<JdIgKindsEnvelope>()!.Kinds!;

            Assert.Equal("mallory", result.Name);
            Assert.Equal(0, result.Level);
            Assert.Equal(JdIgTier.Free, result.Tier);
            Assert.Equal(default, result.At);
            Assert.Equal(Guid.Empty, result.Id);
            Assert.Equal(0, result.Point.X);
            Assert.Null(result.Quota);
            Assert.Equal(5L, result.Limit);
        }

        // ---- Which member a JSON name stands for when the contract does not say ----------------

        private const string Twice = "{\"Name\":\"mallory\",\"IsAdmin\":true,\"admin\":true,\"admin2\":true}";

        private static JsonSerializerOptions NamingNoMember(Action<JsonTypeInfo> then) =>
            new()
            {
                PropertyNameCaseInsensitive = true,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver()
                    .WithAddedModifier(static info =>
                    {
                        foreach (var property in info.Properties) property.AttributeProvider = null;
                    })
                    .WithAddedModifier(then)
            };

        // A member the serializer leaves out of its contract was allowed to hide the base member
        // of the same name. The lookup then held the private member, which is not ignored, and the
        // payload filled the [IgnoreMap] property behind it.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_APrivateNewPropertyDoesNotUncoverTheIgnoredOne()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPrivateNew>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.False(((JdIgHiddenBase)result).IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AJsonIgnoredNewPropertyDoesNotUncoverTheIgnoredOne()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgJsonIgnoredNew>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.False(result.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_APrivateNewFieldDoesNotUncoverTheIgnoredOne()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPrivateField>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.False(((JdIgHiddenBase)result).IsAdmin);
        }

        // A public field is in the contract only under IncludeFields. Without it the base property
        // is the one written, and it is ignored.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AFieldTheSerializerLeavesOutDoesNotUncoverTheIgnoredOne()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPublicField>(NamingNoMember(policy: null))!;

            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.False(result.IsAdmin);
        }

        // The other way round: an [IgnoreMap] member the serializer leaves out took the name of
        // the open member it does write, and that member was skipped.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AnIgnoredPrivateNewPropertyDoesNotCloseTheOpenOne()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPrivateIgnoredNew>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.True(((JdIgOpenBase)result).IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AnIgnoredPrivatePropertyDoesNotCloseItsCaseTwin()
        {
            var result = Element("{\"isAdmin\":true}").MapFromJsonElement<JdIgCaseTwin>(NamingNoMember(JsonNamingPolicy.CamelCase))!;

            Assert.True(result.IsAdmin);
            Assert.False(result.Own());
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AJsonIgnoredMemberDoesNotCloseTheOneRenamedOverIt()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgRenamedOver>(NamingNoMember(policy: null))!;

            Assert.True(result.Admin);
            Assert.False(result.IsAdmin);
        }

        // Two members the serializer does use, under one JSON name, one of them ignored. Which of
        // the two the contract property writes is not worked out, so the name is skipped.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_SkipsANameSharedWithAnIgnoredMember()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPublicNew>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.False(result.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_SkipsAFieldNameSharedWithAnIgnoredMember()
        {
            var options = NamingNoMember(policy: null);
            options.IncludeFields = true;

            var result = Element(Twice).MapFromJsonElement<JdIgPublicField>(options)!;

            Assert.Equal("mallory", result.Name);
            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.False(result.IsAdmin);
        }

        // With the member named there is nothing to work out: the hiding property is the one
        // written, and it is not ignored.
        [Fact]
        public void Control_WhenTheContractNamesTheMember_TheHidingPropertyIsWritten()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgPublicNew>(new JsonSerializerOptions())!;

            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.True(result.IsAdmin);
        }

        // The serializer does not carry [JsonPropertyName] from a base declaration to an override,
        // so the override is in the contract under its own name. Reading the attribute as
        // inherited left that name matching no member, and the call threw.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AnOverrideDoesNotTakeTheNameOfItsBase()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgNamedOverride>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.False(result.IsAdmin);
        }

        [Theory]
        [InlineData("{\"Name\":\"mallory\",\"IsAdmin\":true}")]
        [InlineData("{\"Name\":\"mallory\",\"admin\":true}")]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_AnOverrideOfARenamedPropertyIsStillBound(string body)
        {
            var result = Element(body).MapFromJsonElement<JdIgOpenNamedOverride>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.True(result.IsAdmin);
        }

        // The serializer keeps both the renamed property and the one it hides.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_ARenamedNewPropertyLeavesTheIgnoredOneIgnored()
        {
            var result = Element(Twice).MapFromJsonElement<JdIgRenamedNew>(NamingNoMember(policy: null))!;

            Assert.False(((JdIgHiddenBase)result).IsAdmin);
            Assert.True(result.IsAdmin);
        }

        // ---- A contract property that can write nothing ----------------------------------------

        // What a trimmed net8.0 app is left with for a [JsonIgnore] property nothing reads: a
        // contract property with no getter, no setter and no member to find. The call threw for a
        // type that has no business being refused.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_PassesAPropertyWithNoGetterAndNoSetter()
        {
            var options = NamingNoMember(static info =>
            {
                if (info.Type == typeof(JdIgOut)) info.Properties.Add(info.CreateJsonPropertyInfo(typeof(string), "gone"));
            });

            var result = Element("{\"name\":\"mallory\",\"gone\":\"x\",\"isAdmin\":true}").MapFromJsonElement<JdIgOut>(options)!;

            Assert.Equal("mallory", result.Name);
            Assert.False(result.IsAdmin);
        }

        private static void AddAGetterOnlyList(JsonTypeInfo info)
        {
            if (info.Type != typeof(JdIgBag)) return;

            var extra = info.CreateJsonPropertyInfo(typeof(List<string>), "extra");
            extra.Get = static target => ((JdIgBag)target).Roles;
            info.Properties.Add(extra);
        }

        // A property a caller adds to be written out only. It has a getter and no setter.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_PassesAPropertyWithOnlyAGetter()
        {
            var result = Element("{\"name\":\"mallory\",\"extra\":[\"admin\"]}").MapFromJsonElement<JdIgBag>(NamingNoMember(AddAGetterOnlyList))!;

            Assert.Equal("mallory", result.Name);
            Assert.Empty(result.Roles);
        }

        // The same property when the serializer is asked to populate: it fills the list through
        // the getter, the list is an ignored member, and nothing here can tell.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_RefusesAGetterOnlyPropertyUnderPopulate()
        {
            var options = NamingNoMember(AddAGetterOnlyList);
            options.PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate;
            var body = Element("{\"name\":\"mallory\",\"extra\":[\"admin\"]}");

            var refusal = Assert.Throws<InvalidOperationException>(() => body.MapFromJsonElement<JdIgBag>(options));

            Assert.Contains("'extra'", refusal.Message);
        }

        [Fact]
        public void Control_TheGetterOnlyPropertyFillsTheIgnoredMemberUnderPopulate()
        {
            var options = NamingNoMember(AddAGetterOnlyList);
            options.PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate;

            var result = JsonSerializer.Deserialize<JdIgBag>("{\"name\":\"mallory\",\"extra\":[\"admin\"]}", options)!;

            Assert.Equal(new[] { "admin" }, result.Roles);
        }

        private static void SwapIsAdminForABareProperty(JsonTypeInfo info)
        {
            if (info.Type != typeof(JdIgTop)) return;

            for (var i = info.Properties.Count - 1; i >= 0; i--)
            {
                if (info.Properties[i].Name == "IsAdmin") info.Properties.RemoveAt(i);
            }

            info.Properties.Add(info.CreateJsonPropertyInfo(typeof(bool), "isAdmin"));
        }

        // On a type built through a constructor, a property with no getter and no setter is not
        // harmless: the serializer hands its value to the parameter of the same name.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_RefusesABarePropertyOnAConstructorBoundType()
        {
            var body = Element(Hostile);

            var refusal = Assert.Throws<InvalidOperationException>(
                () => body.MapFromJsonElement<JdIgTop>(NamingNoMember(SwapIsAdminForABareProperty)));

            Assert.Contains("'isAdmin'", refusal.Message);
        }

        [Fact]
        public void Control_TheBarePropertyWritesTheIgnoredMemberThroughTheConstructor()
        {
            var result = JsonSerializer.Deserialize<JdIgTop>(Hostile, NamingNoMember(SwapIsAdminForABareProperty))!;

            Assert.True(result.IsAdmin);
        }

        // The contract lists a [JsonIgnore] member with nothing to call. On a constructor bound
        // type it is still looked up, and found.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FindsAJsonIgnoredMemberOfARecord()
        {
            var owner = Element("{\"owner\":{\"name\":\"mallory\",\"legacy\":\"x\",\"isAdmin\":true}}")
                .MapFromJsonElement<JdIgUnlistedEnvelope>(NamingNoMember(JsonNamingPolicy.CamelCase))!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.Null(owner.Legacy);
            Assert.False(owner.IsAdmin);
        }

        [Fact]
        public void MapFromJsonElement_WithAGeneratedContext_FindsAJsonIgnoredMemberOfARecord()
        {
            var owner = Element("{\"owner\":{\"name\":\"mallory\",\"legacy\":\"x\",\"isAdmin\":true}}")
                .MapFromJsonElement<JdIgUnlistedEnvelope>(Generated())!.Owner!;

            Assert.Equal("mallory", owner.Name);
            Assert.Null(owner.Legacy);
            Assert.False(owner.IsAdmin);
        }

        // A getter-only member is passed over only while nothing asks the serializer to populate.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_UnderPopulate_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var options = NamingNoMember(JsonNamingPolicy.CamelCase);
            options.PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate;

            var result = Element(Roles).MapFromJsonElement<JdIgRoles>(options)!;

            Assert.Empty(result.Roles);
            Assert.Equal("", result.Profile.Bio);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_UnderPopulateOnTheType_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var result = Element(Roles).MapFromJsonElement<JdIgRolesByType>(NamingNoMember(JsonNamingPolicy.CamelCase))!;

            Assert.Empty(result.Roles);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_UnderPopulateOnTheMember_DoesNotFillAnIgnoredMemberThroughItsGetter()
        {
            var result = Element(Roles).MapFromJsonElement<JdIgRolesByMember>(NamingNoMember(JsonNamingPolicy.CamelCase))!;

            Assert.Empty(result.Roles);
            Assert.Equal(new[] { "reader" }, result.Open);
        }

        // ---- Fields, interfaces and extension data ---------------------------------------------

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FindsAFieldTheSerializerIncludes()
        {
            var result = Element("{\"included\":true,\"plain\":true,\"locked\":true}")
                .MapFromJsonElement<JdIgWithFields>(NamingNoMember(JsonNamingPolicy.CamelCase))!;

            Assert.True(result.Included);
            Assert.False(result.Plain);
            Assert.False(result.Locked);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FindsAPublicFieldUnderIncludeFields()
        {
            var options = NamingNoMember(JsonNamingPolicy.CamelCase);
            options.IncludeFields = true;

            var result = Element("{\"included\":true,\"plain\":true,\"locked\":true}").MapFromJsonElement<JdIgWithFields>(options)!;

            Assert.True(result.Included);
            Assert.True(result.Plain);
            Assert.False(result.Locked);
        }

        // The contract of an interface lists the properties of the interfaces it extends.
        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_FindsTheMembersOfABaseInterface()
        {
            var shape = Element("{\"shape\":{\"$type\":\"circle\",\"name\":\"c\",\"radius\":2,\"isAdmin\":true}}")
                .MapFromJsonElement<JdIgShapeEnvelope>(NamingNoMember(JsonNamingPolicy.CamelCase))!.Shape!;

            var circle = Assert.IsType<JdIgCircle>(shape);
            Assert.Equal("c", circle.Name);
            Assert.Equal(2, circle.Radius);
            Assert.False(circle.IsAdmin);
        }

        // An ignored extension data member collects nothing: the serializer hands unmatched keys
        // only to a member that has a setter.
        [Fact]
        public void MapFromJsonElement_AnIgnoredExtensionDataMemberCollectsNothing()
        {
            var result = Element("{\"name\":\"mallory\",\"role\":\"admin\"}").MapFromJsonElement<JdIgExtra>()!;

            Assert.Equal("mallory", result.Name);
            Assert.Empty(result.Extra);
        }

        [Fact]
        public void Control_AnExtensionDataMemberWithoutIgnoreMapStillCollects()
        {
            var result = Element("{\"name\":\"mallory\",\"role\":\"admin\"}").MapFromJsonElement<JdIgOpenExtra>()!;

            Assert.Equal("mallory", result.Name);
            Assert.Equal("admin", result.Extra["role"].GetString());
        }

        // A modifier that renames the [IgnoreMap] property to the JSON name of a [JsonIgnore]
        // member, in a contract that no longer lists that member. The name was matched to the
        // [JsonIgnore] member, which is not ignored for mapping, and the setter stayed.
        private static void RenameIsAdminOverNote(JsonTypeInfo info)
        {
            if (info.Type != typeof(JdIgNoted)) return;

            for (var i = info.Properties.Count - 1; i >= 0; i--)
            {
                if (info.Properties[i].Name == "Note") info.Properties.RemoveAt(i);
            }

            foreach (var property in info.Properties)
            {
                if (property.Name == "IsAdmin") property.Name = "Note";
            }
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_RefusesAWritablePropertyNamedLikeAJsonIgnoredMember()
        {
            var body = Element("{\"name\":\"mallory\",\"note\":true}");

            var refusal = Assert.Throws<InvalidOperationException>(
                () => body.MapFromJsonElement<JdIgNoted>(NamingNoMember(RenameIsAdminOverNote)));

            Assert.Contains("'Note'", refusal.Message);
        }

        [Fact]
        public void Control_TheRenamedPropertyWritesTheIgnoredMemberThroughTheSerializer()
        {
            var result = JsonSerializer.Deserialize<JdIgNoted>("{\"name\":\"mallory\",\"note\":true}", NamingNoMember(RenameIsAdminOverNote))!;

            Assert.True(result.IsAdmin);
        }

        [Fact]
        public void Control_WhenTheContractNamesNoMember_AJsonIgnoredMemberLeftAloneIsStillPassed()
        {
            var result = Element("{\"name\":\"mallory\",\"note\":\"x\",\"isAdmin\":true}")
                .MapFromJsonElement<JdIgNoted>(NamingNoMember(policy: null))!;

            Assert.Equal("mallory", result.Name);
            Assert.Null(result.Note);
            Assert.False(result.IsAdmin);
        }

        // [JsonNumberHandling] on a collection is valid only with the collection's built-in
        // converter. With the ignored member's converter swapped and the attribute left on, the
        // serializer threw for every payload, one without the key included.
        [Theory]
        [InlineData("{\"name\":\"mallory\"}")]
        [InlineData("{\"name\":\"mallory\",\"scores\":[\"1\",2]}")]
        public void MapFromJsonElement_AnIgnoredCollectionWithNumberHandlingKeepsItsInitialValue(string body)
        {
            var result = Element(body).MapFromJsonElement<JdIgScored>()!;

            Assert.Equal("mallory", result.Name);
            Assert.Equal(new[] { 7 }, result.Scores);
        }

        [Fact]
        public void Control_NumberHandlingOnACollectionWithoutIgnoreMapStillApplies()
        {
            var result = Element("{\"name\":\"mallory\",\"scores\":[\"1\",2]}").MapFromJsonElement<JdIgOpenScored>()!;

            Assert.Equal(new[] { 1, 2 }, result.Scores);
        }

        // A property a caller adds to be written out only, a string this time. The serializer
        // cannot populate a string, so it writes nothing through it whatever the options prefer,
        // and the call was refused all the same.
        private static void AddAGetterOnlyString(JsonTypeInfo info)
        {
            if (info.Type != typeof(JdIgBag)) return;

            var display = info.CreateJsonPropertyInfo(typeof(string), "display");
            display.Get = static target => "display of " + ((JdIgBag)target).Name;
            info.Properties.Add(display);
        }

        [Fact]
        public void MapFromJsonElement_WhenTheContractNamesNoMember_PassesAGetterOnlyStringUnderPopulate()
        {
            var options = NamingNoMember(AddAGetterOnlyString);
            options.PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate;

            var result = Element("{\"name\":\"mallory\",\"display\":\"x\"}").MapFromJsonElement<JdIgBag>(options)!;

            Assert.Equal("mallory", result.Name);
            Assert.Empty(result.Roles);
        }

        // A struct can declare a parameterless constructor. The ignored argument was built by
        // calling it, so it held 7 when the payload sent the key and 0 when it did not, and a
        // constructor that throws failed every call for the type.
        [Theory]
        [InlineData("{\"seeded\":{\"name\":\"mallory\",\"seed\":{\"number\":99}}}")]
        [InlineData("{\"seeded\":{\"name\":\"mallory\"}}")]
        public void MapFromJsonElement_AnIgnoredStructConstructorMemberIsZeroedWithoutCallingItsConstructor(string body)
        {
            var seeded = Element(body).MapFromJsonElement<JdIgSeededEnvelope>()!.Seeded!;

            Assert.Equal("mallory", seeded.Name);
            Assert.Equal(0, seeded.Seed.Number);
        }

        [Fact]
        public void MapFromJsonElement_AnIgnoredStructWhoseConstructorThrowsDoesNotFailTheCall()
        {
            var fused = Element("{\"fused\":{\"name\":\"mallory\",\"fuse\":{\"number\":99}}}")
                .MapFromJsonElement<JdIgSeededEnvelope>()!.Fused!;

            Assert.Equal("mallory", fused.Name);
            Assert.Equal(0, fused.Fuse.Number);
        }

        [Fact]
        public void Control_CallerOptionsAreNotChanged()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            using var doc = JsonDocument.Parse(Body);
            doc.MapFromJsonDocument<JdIgOut>(options);

            Assert.True(JsonSerializer.Deserialize<JdIgOut>(Body, options)!.IsAdmin);
        }
    }
}
