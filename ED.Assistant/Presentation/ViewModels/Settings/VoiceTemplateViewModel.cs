using ED.Assistant.Domain.Config;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>One announcement of Settings → Voice: its wording, editable, with its default to go back to.</summary>
public sealed partial class VoiceTemplateViewModel(VoiceTemplate template) : ObservableObject
{
	public VoiceTemplate Template { get; } = template;

	public string Key => Template.Key;

	public string Title => Template.Title;

	public string Description => Template.Description;

	public string PlaceholdersText => Template.Placeholders.Count == 0
		? "No placeholders: a fixed warning."
		: "Placeholders: " + string.Join(", ", Template.Placeholders.Select(p => "{" + p + "}"));

	/// <summary>What is said; empty keeps the announcement silent.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsDefault), nameof(IsSilent))]
	public partial string Text { get; set; } = template.Default;

	public bool IsDefault => Text == Template.Default;

	/// <summary>Off mutes the announcement in game but keeps its wording; the Test button still says it.</summary>
	[ObservableProperty]
	public partial bool IsEnabled { get; set; } = true;

	public bool IsSilent => string.IsNullOrWhiteSpace(Text);

	/// <summary>The text with the example values, as the Test button says it.</summary>
	public string Preview => VoiceTemplates.Render(Text, Template.Example);

	[RelayCommand]
	private void Reset() => Text = Template.Default;
}
