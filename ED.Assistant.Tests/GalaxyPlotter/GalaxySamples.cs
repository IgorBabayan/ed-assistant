namespace ED.Assistant.Tests.GalaxyPlotter;

/// <summary>A Galaxy Plotter reply as Spansh's results API sends it, trimmed to four systems.</summary>
internal static class GalaxySamples
{
    public const string Job = "5B050EBA-F4B2-11F1-B970-B1D14B1E1824";
    public const string Link = "https://spansh.co.uk/exact-plotter/results/" + Job;

    public const string Reply = """
        {"created_at":"2026-12-10 15:58:01","job":"5B050EBA-F4B2-11F1-B970-B1D14B1E1824",
         "parameters":{"source":"Preia Phoe PT-R d4-96","destination":"Colonia","is_supercharged":0,"use_supercharge":1,
                       "refuel_every_scoopable":1,"jumps":[{"name":"not a route"}]},
         "result":{"refuel_every_scoopable":true,"jumps":[
           {"distance":0,"distance_to_destination":9989.18,"fuel_in_tank":128,"fuel_used":0,"has_neutron":false,
            "id64":"3307955080619","is_scoopable":false,"must_inject":0,"must_refuel":false,"name":"Preia Phoe PT-R d4-96",
            "x":-5053.65625,"y":-1020.84375,"z":10871.0625},
           {"distance":79.96,"fuel_in_tank":121.73,"fuel_used":6.27,"has_neutron":true,"id64":"1108931825075",
            "is_scoopable":false,"must_inject":0,"must_refuel":false,"name":"Preia Phoe TZ-P d5-32","x":-5063.8,"y":-1033,"z":10949.4},
           {"distance":495.07,"fuel_in_tank":128,"fuel_used":6.71,"has_neutron":true,"id64":"971834861292",
            "is_scoopable":true,"must_inject":0,"must_refuel":true,"name":"Prua Phoe ZJ-R e4-226","x":-5303.7,"y":-1017.3,"z":11382.25},
           {"distance":61.2,"fuel_in_tank":120,"fuel_used":8,"has_neutron":false,"is_scoopable":true,"must_refuel":false,"name":"Colonia"}]},
         "state":"completed","status":"ok","updated_at":"2026-12-10 15:58:03"}
        """;

    public static readonly string[] Systems = ["Preia Phoe PT-R d4-96", "Preia Phoe TZ-P d5-32", "Prua Phoe ZJ-R e4-226", "Colonia"];
}
