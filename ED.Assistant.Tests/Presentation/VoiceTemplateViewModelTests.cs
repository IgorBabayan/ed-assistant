using ED.Assistant.Domain.Config;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Presentation;

/// <summary>One announcement of Settings → Voice: its row in the list and its editor.</summary>
public sealed class VoiceTemplateViewModelTests
{
    [Fact]
    public void Placeholders_AreChipsWithTheExampleValue()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HighGravity));

        Assert.True(row.HasPlaceholders);
        Assert.Equal(new[] { "{body}", "{gravity}", "{system}" }, row.Placeholders.Select(p => p.Token));
        Assert.Equal(new[] { "body", "gravity", "system" }, row.Placeholders.Select(p => p.Name));
        Assert.Equal("Example: 2.4 g", row.Placeholders.Single(p => p.Name == "gravity").Example);
    }

    [Fact]
    public void Placeholders_ForAFixedWarning_AreNone()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.Overheating));

        Assert.False(row.HasPlaceholders);
        Assert.Empty(row.Placeholders);
    }

    [Fact]
    public void Category_ComesFromTheTemplate()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.FirstSample));

        Assert.Equal(VoiceTemplateCategory.Exobiology, row.Category);
        Assert.Equal("Exobiology", row.CategoryTitle);
    }

    [Fact]
    public void InsertPlaceholder_GoesAtTheCursor_AndMovesItAfter()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HullLow)) { Text = "Hull at now." };
        row.CaretIndex = "Hull at ".Length;

        row.InsertPlaceholderCommand.Execute("hull");

        Assert.Equal("Hull at {hull}now.", row.Text);
        Assert.Equal("Hull at {hull}".Length, row.CaretIndex);

        // Clicked again: follows the first one
        row.InsertPlaceholderCommand.Execute("{hull}");
        Assert.Equal("Hull at {hull}{hull}now.", row.Text);
    }

    [Fact]
    public void InsertPlaceholder_CursorOutsideTheText_AppendsIt()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HullLow)) { Text = "Hull " };
        row.CaretIndex = 99;

        row.InsertPlaceholderCommand.Execute("hull");

        Assert.Equal("Hull {hull}", row.Text);
        Assert.Equal(row.Text.Length, row.CaretIndex);
    }

    [Fact]
    public void InsertPlaceholder_WithoutName_ChangesNothing()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HullLow));

        row.InsertPlaceholderCommand.Execute(null);
        row.InsertPlaceholderCommand.Execute(" ");

        Assert.True(row.IsDefault);
    }

    [Fact]
    public void Text_RefreshesThePreview()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HullLow));
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        row.Text = "Hull {hull}!";

        Assert.Contains(nameof(VoiceTemplateViewModel.Preview), changed);
        Assert.Equal("Hull 40 percent!", row.Preview);
    }

    [Theory]
    [InlineData("")]
    [InlineData("gravity")]          // title
    [InlineData("LAND SLOWLY")]      // description, any case
    [InlineData("navigation")]       // category
    [InlineData("is {gravity}")]     // wording
    public void Matches_TitleDescriptionCategoryOrWording(string query)
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HighGravity));

        Assert.True(row.Matches(query));
    }

    [Fact]
    public void Matches_SomethingElse_IsFalse()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HighGravity));

        Assert.False(row.Matches("motherlode"));
    }
}
