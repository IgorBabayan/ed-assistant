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

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Progress_SettlesOpenOrClosed(bool isExpanded, double progress)
        => Assert.Equal(progress, CollapsiblePanel.ProgressFor(isExpanded));

    [Fact]
    public void Progress_IsALocalValue_SoTheEndOfATransitionKeepsTheGroupOpen()
    {
        // SetCurrentValue would be lost when the transition's animated value is removed:
        // the group opened and closed again right after (regression)
        var source = File.ReadAllText(Path.Combine(FindProjectFolder(), "Presentation", "Controls", "CollapsiblePanel.cs"));

        Assert.DoesNotContain("SetCurrentValue(ProgressProperty", source, StringComparison.Ordinal);
        Assert.Contains("Progress = ProgressFor(IsExpanded);", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Animation_LastsTheDesignDuration()
        => Assert.InRange(CollapsiblePanel.AnimationDuration.TotalMilliseconds, 180, 220);

    private static string FindProjectFolder()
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
