using ED.Assistant.Domain.Config;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>A {name} chip of the announcement editor: a click inserts <see cref="Token"/> at the cursor.</summary>
/// <param name="Example">The value the Test button says for it, shown as the chip's tooltip.</param>
public sealed record VoiceTemplatePlaceholder(string Name, string Token, string Example);

/// <summary>
/// One announcement of Settings → Voice: a compact row in the list (name, switch, test) and, when selected,
/// the editor of its wording with its default to go back to.
/// </summary>
public sealed partial class VoiceTemplateViewModel : ObservableObject
{
	public VoiceTemplateViewModel(VoiceTemplate template)
	{
		Template = template;
		Text = template.Default;
		CategoryTitle = VoiceTemplates.TitleOf(template.Category);
		// Built once: the chips never change, only the text they are inserted into
		Placeholders =
		[
			.. template.Placeholders.Select(name => new VoiceTemplatePlaceholder(
				name,
				"{" + name + "}",
				template.Example.TryGetValue(name, out var example) ? "Example: " + example : "No example value"))
		];
	}

	public VoiceTemplate Template { get; }

	public string Key => Template.Key;

	public string Title => Template.Title;

	public string Description => Template.Description;

	public VoiceTemplateCategory Category => Template.Category;

	public string CategoryTitle { get; }

	/// <summary>Chips of the editor, in the order the announcement documents them.</summary>
	public IReadOnlyList<VoiceTemplatePlaceholder> Placeholders { get; }

	public bool HasPlaceholders => Placeholders.Count > 0;

	/// <summary>What is said; empty keeps the announcement silent.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsDefault), nameof(IsSilent), nameof(Preview))]
	public partial string Text { get; set; } = string.Empty;

	/// <summary>Cursor of the message box (bound two way): where a placeholder chip inserts its {name}.</summary>
	[ObservableProperty]
	public partial int CaretIndex { get; set; }

	public bool IsDefault => Text == Template.Default;

	/// <summary>Off mutes the announcement in game but keeps its wording; the Test button still says it.</summary>
	[ObservableProperty]
	public partial bool IsEnabled { get; set; } = true;

	/// <summary>Shown in the editor.</summary>
	[ObservableProperty]
	public partial bool IsSelected { get; set; }

	/// <summary>False when the search or the enabled / disabled filter hides the row.</summary>
	[ObservableProperty]
	public partial bool IsVisible { get; set; } = true;

	public bool IsSilent => string.IsNullOrWhiteSpace(Text);

	/// <summary>The text with the example values, as the Test button says it.</summary>
	public string Preview => VoiceTemplates.Render(Text, Template.Example);

	/// <summary>True when <paramref name="query"/> (already trimmed) is in the name, description, group or wording.</summary>
	public bool Matches(string query) =>
		query.Length == 0 ||
		Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
		Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
		CategoryTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
		Text.Contains(query, StringComparison.OrdinalIgnoreCase);

	[RelayCommand]
	private void Reset() => Text = Template.Default;

	/// <summary>Inserts {name} at the cursor and moves the cursor after it, so chips can be clicked in a row.</summary>
	[RelayCommand]
	private void InsertPlaceholder(string? name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return;

		var token = name.StartsWith('{') ? name : "{" + name + "}";
		var text = Text;
		var at = Math.Clamp(CaretIndex, 0, text.Length);

		Text = text.Insert(at, token);
		CaretIndex = at + token.Length;
	}
}
