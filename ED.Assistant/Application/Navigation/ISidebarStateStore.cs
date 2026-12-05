namespace ED.Assistant.Application.Navigation;

/// <summary>Keeps <see cref="SidebarState"/> between runs.</summary>
public interface ISidebarStateStore
{
	SidebarState Load();

	/// <summary>Saved in the background; the latest call wins.</summary>
	void Save(SidebarState state);
}
