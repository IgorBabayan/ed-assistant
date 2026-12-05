using ED.Assistant.Domain.Config;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>A group of the announcement list of Settings → Voice: Exobiology, Exploration, Navigation, General.</summary>
public sealed partial class VoiceTemplateGroupViewModel(VoiceTemplateCategory category, IReadOnlyList<VoiceTemplateViewModel> items)
	: ObservableObject
{
	public VoiceTemplateCategory Category { get; } = category;

	public string Title { get; } = VoiceTemplates.TitleOf(category).ToUpperInvariant();

	public MaterialIconKind Icon { get; } = category switch
	{
		VoiceTemplateCategory.Exobiology => MaterialIconKind.Leaf,
		VoiceTemplateCategory.Exploration => MaterialIconKind.Telescope,
		VoiceTemplateCategory.Navigation => MaterialIconKind.CompassOutline,
		_ => MaterialIconKind.BellOutline
	};

	/// <summary>Every announcement of the group; hidden ones stay in the list (no rows rebuilt while searching).</summary>
	public IReadOnlyList<VoiceTemplateViewModel> Items { get; } = items;

	/// <summary>Rows the search and the filter leave visible.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasVisible))]
	public partial int VisibleCount { get; private set; } = items.Count;

	public bool HasVisible => VisibleCount > 0;

	/// <summary>Called after the rows' <see cref="VoiceTemplateViewModel.IsVisible"/> changed.</summary>
	public void Refresh()
	{
		var visible = 0;
		foreach (var item in Items)
		{
			if (item.IsVisible)
				visible++;
		}

		VisibleCount = visible;
	}
}
