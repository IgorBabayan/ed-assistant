namespace ED.Assistant.Application.Navigation;

/// <summary>The navigation sidebar between runs: its mode, its open groups and the commander's favorites.</summary>
/// <param name="IsCollapsed">Icon-only rail instead of the full sidebar.</param>
/// <param name="IsAccordionMode">Opening a group closes the others.</param>
/// <param name="ExpandedGroups">Keys of the open groups; null until the commander opens or closes one.</param>
/// <param name="Favorites">Page keys pinned at the top of the sidebar, in their order.</param>
public sealed record SidebarState(
	bool IsCollapsed = false,
	bool IsAccordionMode = false,
	IReadOnlyList<string>? ExpandedGroups = null,
	IReadOnlyList<string>? Favorites = null)
{
	/// <summary>Drops empty and repeated keys (hand-edited or broken files), keeping the first of each.</summary>
	public SidebarState Normalize() => this with
	{
		ExpandedGroups = ExpandedGroups is null ? null : Clean(ExpandedGroups),
		Favorites = Favorites is null ? null : Clean(Favorites)
	};

	private static string[] Clean(IReadOnlyList<string> keys)
	{
		var seen = new HashSet<string>(StringComparer.Ordinal);
		var result = new List<string>(keys.Count);
		foreach (var key in keys)
		{
			if (!string.IsNullOrWhiteSpace(key) && seen.Add(key))
				result.Add(key);
		}

		return [.. result];
	}
}
