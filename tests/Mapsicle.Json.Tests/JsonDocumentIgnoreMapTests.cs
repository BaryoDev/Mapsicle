using System.Text.Json;
using System.Text.Json.Serialization;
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
