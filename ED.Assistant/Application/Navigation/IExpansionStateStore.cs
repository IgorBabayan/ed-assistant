namespace ED.Assistant.Application.Navigation;

/// <summary>
/// The open / closed state of the pages' expand-collapse buttons, kept while the commander moves between
/// pages and between runs. Keys are page-specific ("journal/json", "exobiology/&lt;system&gt;/planet/3").
/// Only the buttons moved away from their default are stored.
/// </summary>
public interface IExpansionStateStore
{
	/// <summary>Whether <paramref name="key"/> is open; <paramref name="defaultValue"/> while it was never changed.</summary>
	bool IsExpanded(string key, bool defaultValue);

	/// <summary>Remembers <paramref name="key"/> as open or closed; saved in the background.</summary>
	void SetExpanded(string key, bool isExpanded, bool defaultValue);

	/// <summary>The stored keys starting with <paramref name="prefix"/> and their state, for a page restoring many at once.</summary>
	IReadOnlyList<KeyValuePair<string, bool>> GetAll(string prefix);

	/// <summary>
	/// Forgets every key starting with <paramref name="prefix"/>, except those starting with <paramref name="keepPrefix"/>:
	/// a page keeping one system's state drops the others' when it moves on.
	/// </summary>
	void Forget(string prefix, string? keepPrefix = null);
}
