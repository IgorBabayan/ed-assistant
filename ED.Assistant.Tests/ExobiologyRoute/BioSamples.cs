using System.Text;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>Spansh body search replies, cut down to the fields the plugin reads (shapes as of December 2026).</summary>
internal static class BioSamples
{
    public const string Reference = "4A293662-F24F-11F1-883C-F6240FB37C24";
    public const string Link = "https://www.spansh.co.uk/bodies/search/" + Reference + "/1";

    /// <summary>The saved search the recall gives back, sent again for every page.</summary>
    public const string Search = """{"filters":{"signals":[{"comparison":"<=>","count":[2,40],"name":"Biological"}]},"page":0,"reference_system":"Wregoe FY-S b58-8","size":10,"sort":[{"distance":{"direction":"asc"}}]}""";

    /// <summary>Sampled: Spansh lists its genuses.</summary>
    public const string Collected = """
        {"name":"Wregoe FY-S b58-4 C 1","system_name":"Wregoe FY-S b58-4","subtype":"High metal content world",
         "genuses":[{"name":"Bacterial"},{"name":"Stratum"}],
         "signals":[{"count":2,"name":"Biological"},{"count":5,"name":"Human"}]}
        """;

    /// <summary>Not sampled yet: no genuses at all.</summary>
    public const string NotCollected = """
        {"name":"Wregoe DD-T b58-6 A 1","system_name":"Wregoe DD-T b58-6","subtype":"High metal content world",
         "signals":[{"count":6,"name":"Planetary Mining Location"},{"count":2,"name":"Biological"}]}
        """;

    public static string Body(string system, string name, int biological, bool collected) =>
        $$"""{"name":"{{name}}","system_name":"{{system}}","signals":[{"count":{{biological}},"name":"Biological"}]{{(collected ? ""","genuses":[{"name":"Bacterial"}]""" : "")}}}""";

    public static string Recall(int count, params string[] bodies) =>
        $$"""{"count":{{count}},"from":0,"reference":"{{Reference}}","search_reference":"{{Reference}}","size":10,"search":{{Search}},"results":[{{string.Join(",", bodies)}}]}""";

    public static string Page(int count, params string[] bodies) =>
        $$"""{"count":{{count}},"from":0,"size":500,"results":[{{string.Join(",", bodies)}}]}""";

    public static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json);
}
