using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Converters;

namespace ED.Assistant.Tests.Journal;

public class ParentConverterTests
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new ParentConverter());
        return options;
    }

    [Fact]
    public void Read_ParsesTypeAndBodyId()
    {
        var parents = JsonSerializer.Deserialize<List<Parent>>("""[{"Planet":3},{"Null":1},{"Star":0}]""", Options)!;

        Assert.Collection(parents,
            p => { Assert.Equal("Planet", p.Type); Assert.Equal(3, p.BodyId); },
            p => { Assert.Equal("Null", p.Type); Assert.Equal(1, p.BodyId); },
            p => { Assert.Equal("Star", p.Type); Assert.Equal(0, p.BodyId); });
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"Star":"zero"}""")]
    [InlineData("""{"Star":1.5}""")]
    [InlineData("[]")]
    [InlineData("42")]
    public void Read_Throws_ForInvalidShape(string json)
        => Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Parent>(json, Options));

    [Fact]
    public void Write_RoundTrips()
    {
        var json = JsonSerializer.Serialize(new Parent { Type = "Star", BodyId = 7 }, Options);

        Assert.Equal("""{"Star":7}""", json);

        var back = JsonSerializer.Deserialize<Parent>(json, Options)!;
        Assert.Equal("Star", back.Type);
        Assert.Equal(7, back.BodyId);
    }
}
