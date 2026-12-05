using ED.Assistant.Presentation.Controls;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Sidebar groups open and close with a smooth height change.</summary>
public sealed class CollapsiblePanelTests
{
    [Theory]
    [InlineData(200, 0, 0)]
    [InlineData(200, 0.5, 100)]
    [InlineData(200, 1, 200)]
    [InlineData(200, -0.2, 0)]   // easing overshoot
    [InlineData(200, 1.3, 200)]
    [InlineData(200, double.NaN, 0)]
    public void VisibleHeight_IsTheProgressShareOfTheChild(double full, double progress, double expected)
        => Assert.Equal(expected, CollapsiblePanel.VisibleHeight(full, progress), 6);

    [Fact]
    public void Animation_LastsTheDesignDuration()
        => Assert.InRange(CollapsiblePanel.AnimationDuration.TotalMilliseconds, 180, 220);
}
