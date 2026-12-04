namespace ED.Assistant.Domain.Route;

/// <summary>One system of the plotted route in NavRoute.json.</summary>
/// <param name="StarClass">The arrival star: "K", "M_RedGiant", "DA", "N", "TTS"...</param>
public sealed record NavRouteEntry(string StarSystem, long SystemAddress, string StarClass, double X, double Y, double Z)
{
	/// <summary>Fuel can be scooped from the arrival star (O, B, A, F, G, K, M and their giants).</summary>
	public bool IsScoopable { get; } = IsScoopableClass(StarClass);

	/// <summary>Neutron star: a supercharged jump, and a hazard to fly into.</summary>
	public bool IsNeutron => StarClass == "N";

	/// <summary>White dwarf ("D", "DA", "DAB"...): a small boost, and a hazard to fly into.</summary>
	public bool IsWhiteDwarf => StarClass.Length > 0 && StarClass[0] == 'D';

	public double DistanceTo(NavRouteEntry other)
	{
		var dx = X - other.X;
		var dy = Y - other.Y;
		var dz = Z - other.Z;
		return Math.Sqrt(dx * dx + dy * dy + dz * dz);
	}

	/// <summary>
	/// "KGBFOAM": the class letter alone or followed by a giant suffix ("K_OrangeGiant"). "AeBe"
	/// (a proto-star) starts with A but is not scoopable.
	/// </summary>
	internal static bool IsScoopableClass(string starClass) =>
		starClass.Length > 0 &&
		"OBAFGKM".Contains(starClass[0]) &&
		(starClass.Length == 1 || starClass[1] == '_');
}
