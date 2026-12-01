using ED.Assistant.Presentation.ViewModels.Inventory;

namespace ED.Assistant.Presentation.Helpers.Inventory;

/// <summary>Search, type filter and sort shared by the Materials and Ship Locker pages.</summary>
public static class InventoryQuery
{
	public static IEnumerable<InventoryItemViewModel> Apply(IEnumerable<InventoryItemViewModel> items,
		string? search, string? category, string? sort, Func<InventoryItemViewModel, bool>? include = null)
	{
		var query = items;

		if (!string.IsNullOrWhiteSpace(search))
		{
			var text = search.Trim();
			query = query.Where(x => x.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
		}

		if (!string.IsNullOrEmpty(category) && category != InventoryCategories.All)
			query = query.Where(x => x.Category == category);

		if (include is not null)
			query = query.Where(include);

		return Sort(query, sort);
	}

	public static IEnumerable<InventoryItemViewModel> Sort(IEnumerable<InventoryItemViewModel> items, string? sort)
	{
		var byName = StringComparer.CurrentCultureIgnoreCase;

		return sort switch
		{
			InventorySort.Type => items.OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.Name, byName),
			InventorySort.Grade => items.OrderByDescending(x => x.Grade).ThenBy(x => x.Name, byName),
			InventorySort.Amount => items.OrderByDescending(x => x.Count).ThenBy(x => x.Name, byName),
			InventorySort.Favorites => items.OrderByDescending(x => x.IsFavorite).ThenBy(x => x.Name, byName),
			_ => items.OrderBy(x => x.Name, byName)
		};
	}

	/// <summary>Sum of the amounts of one type, or of all of them for <see cref="InventoryCategories.All"/>.</summary>
	public static int Total(IEnumerable<InventoryItemViewModel> items, string category = InventoryCategories.All) =>
		category == InventoryCategories.All
			? items.Sum(x => x.Count)
			: items.Where(x => x.Category == category).Sum(x => x.Count);
}
