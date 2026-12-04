using ED.Assistant.Application.Exobiology;
using ED.Assistant.Presentation.Helpers.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

/// <summary>The dashboard banner while a species is being sampled.</summary>
public sealed class SampleDistanceDisplayTests
{
    private static SampleProgress Progress(double? nearest, double? range = 500, int samples = 1, string body = "Sol 3 a") =>
        new("Stratum Tectonicas", "$Codex_Ent_Stratum_07_Name;", body, samples, range, nearest);

    [Fact]
    public void NoSpecies_IsHidden()
    {
        var display = SampleDistanceDisplay.From(null);

        Assert.Same(SampleDistanceDisplay.Hidden, display);
        Assert.False(display.IsVisible);
        Assert.False(display.IsTooClose);
    }

    [Fact]
    public void TooClose_SaysHowMuchFurther()
    {
        var display = SampleDistanceDisplay.From(Progress(183.7));

        Assert.True(display.IsVisible);
        Assert.True(display.IsTooClose);
        Assert.False(display.IsClear);
        Assert.Equal("Stratum Tectonicas", display.Species);
        Assert.Equal("Sample 1 of 3 · Sol 3 a", display.Stage);
        Assert.Equal("183 m / 500 m", display.Distance);
        Assert.Equal("Move 317 m further", display.Hint);
        Assert.Equal(183.7 / 500 * 100, display.Percent, 6);
    }

    [Fact]
    public void Clear_IsFull()
    {
        var display = SampleDistanceDisplay.From(Progress(1_250.2, samples: 2, body: ""));

        Assert.True(display.IsClear);
        Assert.False(display.IsTooClose);
        Assert.Equal("Sample 2 of 3", display.Stage);
        Assert.Equal("1,250 m / 500 m", display.Distance);
        Assert.Equal("Clear to sample", display.Hint);
        Assert.Equal(100, display.Percent);
    }

    [Fact]
    public void Unknowns_AreSaid()
    {
        var noPosition = SampleDistanceDisplay.From(Progress(null));
        Assert.Equal("— / 500 m", noPosition.Distance);
        Assert.Equal("Position unknown", noPosition.Hint);
        Assert.Equal(0, noPosition.Percent);

        var noRange = SampleDistanceDisplay.From(Progress(42, range: null));
        Assert.Equal("42 m / —", noRange.Distance);
        Assert.Equal("Colony range unknown", noRange.Hint);
        Assert.Equal(0, noRange.Percent);
    }
}
