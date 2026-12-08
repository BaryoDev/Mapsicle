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
