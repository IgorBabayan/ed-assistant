namespace ED.Assistant.Presentation.Helpers.Inventory;

/// <summary>
/// Engineering materials of the Materials journal event: grade, storage cap and a short description.
/// Keyed by the journal symbol ("antimony", "chemicalmanipulators", "encryptionarchives"), case-insensitive.
/// Unknown symbols (new materials, Odyssey items) have no grade and keep the per-category cap.
/// </summary>
public static class MaterialCatalog
{
	public const string Raw = "Raw";
	public const string Manufactured = "Manufactured";
	public const string Encoded = "Encoded";

	public const int MinGrade = 1;
	public const int MaxGrade = 5;

	/// <summary>Cap per item when the grade is not known (the app's previous fixed caps).</summary>
	public const int DefaultCapacity = 300;
	public const int DefaultSynthesisCapacity = 250;

	private static readonly Dictionary<string, int> Grades = BuildGrades();

	/// <summary>Grade 1…5 of a material, or 0 when the symbol is unknown.</summary>
	public static int GetGrade(string? symbol) =>
		!string.IsNullOrWhiteSpace(symbol) && Grades.TryGetValue(symbol.Trim(), out var grade) ? grade : 0;

	/// <summary>
	/// How many of an item can be stored: 300 / 250 / 200 / 150 / 100 for grade 1…5.
	/// Without a grade: 300 for raw and ship locker items, 250 for manufactured and encoded.
	/// </summary>
	public static int GetCapacity(string category, int grade) => grade is >= MinGrade and <= MaxGrade
		? 350 - 50 * grade
		: category is Manufactured or Encoded ? DefaultSynthesisCapacity : DefaultCapacity;

	/// <summary>"Very common" … "Very rare", as the game names the grades.</summary>
	public static string GetRarity(int grade) => grade switch
	{
		1 => "Very common",
		2 => "Common",
		3 => "Standard",
		4 => "Rare",
		5 => "Very rare",
		_ => string.Empty
	};

	/// <summary>One line under the name: "Rare raw element", "Very common manufactured component".</summary>
	public static string Describe(string category, int grade)
	{
		var kind = category switch
		{
			Raw => "raw element",
			Manufactured => "manufactured component",
			Encoded => "encoded data",
			_ => category.ToLowerInvariant()
		};

		var rarity = GetRarity(grade);
		return rarity.Length == 0
			? $"{char.ToUpperInvariant(kind[0])}{kind[1..]}"
			: $"{rarity} {kind}";
	}

	private static Dictionary<string, int> BuildGrades()
	{
		var grades = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

		void Add(int grade, params string[] symbols)
		{
			foreach (var symbol in symbols)
				grades[symbol] = grade;
		}

		// Raw: seven categories of four grades
		Add(1, "carbon", "phosphorus", "sulphur", "iron", "nickel", "rhenium", "lead");
		Add(2, "vanadium", "chromium", "manganese", "zinc", "germanium", "arsenic", "zirconium");
		Add(3, "niobium", "molybdenum", "cadmium", "tin", "tungsten", "mercury", "boron");
		Add(4, "yttrium", "technetium", "ruthenium", "selenium", "tellurium", "polonium", "antimony");

		// Manufactured
		Add(1, "chemicalstorageunits", "temperedalloys", "heatconductionwiring", "basicconductors",
			"mechanicalscrap", "gridresistors", "wornshieldemitters", "compactcomposites", "crystalshards",
			"salvagedalloys", "guardian_sentinel_wreckagecomponents", "guardian_powercell");
		Add(2, "chemicalprocessors", "heatresistantceramics", "heatdispersionplate", "conductivecomponents",
			"mechanicalequipment", "hybridcapacitors", "shieldemitters", "filamentcomposites",
			"uncutfocuscrystals", "galvanisingalloys", "guardian_powerconduit", "unknowncarapace");
		Add(3, "chemicaldistillery", "precipitatedalloys", "heatexchangers", "conductiveceramics",
			"mechanicalcomponents", "electrochemicalarrays", "shieldingsensors", "highdensitycomposites",
			"focuscrystals", "phasealloys", "guardian_sentinel_weaponparts", "guardian_techcomponent",
			"unknownenergycell", "tg_wreckagecomponents", "tg_biomechanicalconduits");
		Add(4, "chemicalmanipulators", "thermicalloys", "heatvanes", "conductivepolymers",
			"configurablecomponents", "polymercapacitors", "compoundshielding", "fedproprietarycomposites",
			"refinedfocuscrystals", "protolightalloys", "unknowntechnologycomponents", "tg_weaponparts");
		Add(5, "pharmaceuticalisolators", "militarygradealloys", "protoheatradiators", "biotechconductors",
			"improvisedcomponents", "militarysupercapacitors", "imperialshielding", "fedcorecomposites",
			"exquisitefocuscrystals", "protoradiolicalloys", "unknownenergysource", "unknowncorechip",
			"tg_propulsionelement");

		// Encoded
		Add(1, "scrambledemissiondata", "disruptedwakeechoes", "shieldcyclerecordings", "encryptedfiles",
			"bulkscandata", "legacyfirmware");
		Add(2, "archivedemissiondata", "fsdtelemetry", "shieldsoakanalysis", "encryptioncodes",
			"scanarchives", "consumerfirmware");
		Add(3, "emissiondata", "wakesolutions", "shielddensityreports", "symmetrickeys", "scandatabanks",
			"industrialfirmware", "unknownshipsignature", "tg_shipflightdata", "tg_shipsystemsdata");
		Add(4, "decodedemissiondata", "hyperspacetrajectories", "shieldpatternanalysis", "encryptionarchives",
			"encodedscandata", "securityfirmware", "unknownwakedata", "tg_interdictiondata");
		Add(5, "compactemissionsdata", "dataminedwake", "shieldfrequencydata", "adaptiveencryptors",
			"classifiedscandata", "embeddedfirmware");

		return grades;
	}
}
