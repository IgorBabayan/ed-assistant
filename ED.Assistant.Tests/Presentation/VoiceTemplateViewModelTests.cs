using ED.Assistant.Domain.Config;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Presentation;

/// <summary>One announcement row of Settings → Voice.</summary>
public sealed class VoiceTemplateViewModelTests
{
    [Fact]
    public void PlaceholdersText_ListsThePlaceholders()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.HighGravity));

        Assert.Equal("Placeholders: {body}, {gravity}, {system}", row.PlaceholdersText);
    }

    [Fact]
    public void PlaceholdersText_ForAFixedWarning_SaysThereAreNone()
    {
        var row = new VoiceTemplateViewModel(VoiceTemplates.Get(VoiceTemplates.Overheating));

        Assert.Equal("No placeholders: a fixed warning.", row.PlaceholdersText);
    }
}
