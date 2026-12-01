namespace ED.Assistant.Application.Favorites;

/// <summary>
/// Items starred by the commander on the Materials and Ship Locker pages, kept between runs.
/// Keys are page-specific ("material:antimony", "ship-locker:graphene").
/// </summary>
public interface IFavoritesStore
{
	bool Contains(string key);

	/// <summary>Stars or un-stars <paramref name="key"/>; saved in the background.</summary>
	void Set(string key, bool isFavorite);
}
