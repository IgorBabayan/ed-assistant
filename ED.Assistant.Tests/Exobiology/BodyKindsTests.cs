using ED.Assistant.Presentation.Helpers.Bodies;
using ExplorerKinds = ED.Assistant.Plugins.Explorer.Valuation.BodyKinds;

namespace ED.Assistant.Tests.Exobiology;

/// <summary>Planet pictures by type: the app and the Explorer plugin map journal classes the same way.</summary>
public sealed class BodyKindsTests
{
    [Theory]
    [InlineData("Earthlike body", "earthlike")]
    [InlineData("Water world", "water")]
    [InlineData("Ammonia world", "ammonia")]
    [InlineData("High metal content body", "hmc")]
    [InlineData("Metal rich body", "metal")]
    [InlineData("Rocky body", "rocky")]
    [InlineData("Rocky ice body", "rockyice")]
    [InlineData("Icy body", "icy")]
    [InlineData("Sudarsky class II gas giant", "gas")]
    [InlineData("Helium rich gas giant", "gas")]
    [InlineData("Gas giant with water based life", "gaswater")]
    [InlineData("Water giant", "gaswater")]
    [InlineData("ICY BODY", "icy")]
    [InlineData("Something new", "unknown")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void PlanetClass_MapsToAKind(string? planetClass, string kind)
    {
        Assert.Equal(kind, BodyKinds.From(planetClass));
        Assert.Equal(kind, ExplorerKinds.From(planetClass));
    }

    [Fact]
    public void Stars_HaveTheirOwnKind()
        => Assert.Equal(BodyKinds.Star, BodyKinds.From(null, "M"));

    [Fact]
    public void EveryKind_HasAPicture()
    {
        var styles = File.ReadAllText(Path.Combine(FindProject(), "Presentation", "Styles", "Pages.axaml"));
        var kinds = typeof(BodyKinds).GetFields()
            .Where(f => f.IsLiteral)
            .Select(f => (string)f.GetRawConstantValue()!);

        Assert.All(kinds, kind => Assert.Contains($"Ellipse.ed-planet[Tag={kind}]", styles));
    }

    private static string FindProject()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "ED.Assistant");
            if (File.Exists(Path.Combine(project, "ED.Assistant.csproj")))
                return project;
        }

        throw new DirectoryNotFoundException("ED.Assistant project folder not found");
    }
}
