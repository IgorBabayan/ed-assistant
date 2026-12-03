using ED.Assistant.Presentation.Controls;
using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Tests.Presentation;

public sealed class ClipboardTextTests
{
    [Theory]
    [InlineData("Sol")]
    [InlineData("Synuefe XR-H d11-102")]
    [InlineData("  Colonia ")]
    public void IsCopyable_SystemNames(string text) => Assert.True(ClipboardText.IsCopyable(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(DashboardSummary.Missing)]
    [InlineData(" " + DashboardSummary.Missing + " ")]
    public void IsCopyable_NotForPlaceholders(string? text) => Assert.False(ClipboardText.IsCopyable(text));

    [Fact]
    public async Task TryCopyAsync_CopiesTheTrimmedName()
    {
        var copied = new List<string>();

        var result = await ClipboardText.TryCopyAsync("  Shinrarta Dezhra ", text =>
        {
            copied.Add(text);
            return Task.CompletedTask;
        });

        Assert.True(result);
        Assert.Equal(["Shinrarta Dezhra"], copied);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(DashboardSummary.Missing)]
    public async Task TryCopyAsync_LeavesTheClipboardAloneForPlaceholders(string? text)
    {
        var calls = 0;

        var result = await ClipboardText.TryCopyAsync(text, _ =>
        {
            calls++;
            return Task.CompletedTask;
        });

        Assert.False(result);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task TryCopyAsync_PassesClipboardFailuresOn()
    {
        // The control logs them; the helper must not swallow them and report a copy that never happened
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ClipboardText.TryCopyAsync("Sol", _ => throw new InvalidOperationException("clipboard busy")));
    }

    [Fact]
    public async Task TryCopyAsync_RequiresAClipboard()
        => await Assert.ThrowsAsync<ArgumentNullException>(() => ClipboardText.TryCopyAsync("Sol", null!));
}
