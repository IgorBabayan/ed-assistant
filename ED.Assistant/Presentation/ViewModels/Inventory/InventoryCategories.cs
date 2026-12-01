using ED.Assistant.Presentation.Helpers.Inventory;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Inventory;

/// <summary>Type keys of the Materials and Ship Locker pages (the journal's group names).</summary>
public static class InventoryCategories
{
	public const string All = "All";

	public const string Raw = MaterialCatalog.Raw;
	public const string Manufactured = MaterialCatalog.Manufactured;
	public const string Encoded = MaterialCatalog.Encoded;

	public const string Items = "Items";
	public const string Components = "Components";
	public const string Consumables = "Consumables";
	public const string Data = "Data";

	public static MaterialIconKind GetIcon(string category) => category switch
	{
		All => MaterialIconKind.CubeOutline,
		Raw => MaterialIconKind.TriangleOutline,
		Manufactured => MaterialIconKind.CogOutline,
		Encoded => MaterialIconKind.Chip,
		Items => MaterialIconKind.PackageVariantClosed,
		Components => MaterialIconKind.CogOutline,
		Consumables => MaterialIconKind.FlaskOutline,
		Data => MaterialIconKind.DatabaseOutline,
		_ => MaterialIconKind.CubeOutline
	};
}

/// <summary>Sort orders of the Materials and Ship Locker tables.</summary>
public static class InventorySort
{
	public const string Name = "Name";
	public const string Type = "Type";
	public const string Grade = "Grade";
	public const string Amount = "Amount";
	public const string Favorites = "Favorites";
}
