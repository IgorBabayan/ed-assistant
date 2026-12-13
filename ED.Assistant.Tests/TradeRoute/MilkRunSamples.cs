namespace ED.Assistant.Tests.TradeRoute;

/// <summary>A real Spansh milk run reply (the first two of its ten loops, as answered on 2026-12-13) and its link.</summary>
internal static class MilkRunSamples
{
    public const string Job = "175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E";

    public const string Link =
        "https://www.spansh.co.uk/milk-run/results/175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E?loop_size=2&max_hop_distance=100&max_system_distance=10000000&min_supply=100&near_market_id=128789730&requires_large_pad=1&top=10&trips_per_station=30&within=50";

    /// <summary>When the reply was made: Spansh showed the prices of the first hop "1 day ago", of the second "4 hours ago".</summary>
    public static readonly DateTimeOffset Now = new(2026, 12, 13, 8, 16, 4, TimeSpan.Zero);

    /// <summary>Spansh's answer while the job is queued.</summary>
    public const string Queued = """{"job":"175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E","state":"queued","status":"queued"}""";

    public const string Results = """
{"created_at":"2026-12-13T08:16:04","job":"175ED2D2-F6C8-11F1-87D7-F1999DC5BB2E","parameters":{"loop_size":"2","max_hop_distance":"100","max_system_distance":"10000000","min_supply":"100","near_market_id":128789730,"requires_large_pad":1,"top":"10","trips_per_station":"30","within":50},"result":{"loops":[{"average_profit":9153,"hops":[{"commodity":{"destination_commodity":{"buy_price":0,"demand":1700,"sell_price":49038,"supply":0},"name":"Silver","profit":14769,"source_commodity":{"buy_price":34269,"demand":1,"sell_price":33438,"supply":1132}},"destination":{"distance_to_arrival":353,"market_id":128778961,"market_updated_at":1797131834,"station":"Bolden's Enterprise","system":"Tir","system_id64":48996147307082,"x":-9532.9375,"y":-923.4375,"z":19799.125},"distance":16.1253936482958,"profit":14769,"source":{"distance_to_arrival":1498,"market_id":128844088,"market_updated_at":1797011014,"station":"Dove Enigma","system":"Colonia","system_id64":3238296097059,"x":-9530.5,"y":-910.28125,"z":19808.125}},{"commodity":{"destination_commodity":{"buy_price":0,"demand":36,"sell_price":8466,"supply":0},"name":"Agronomic Treatment","profit":3537,"source_commodity":{"buy_price":4929,"demand":1,"sell_price":4780,"supply":1854}},"destination":{"distance_to_arrival":1498,"market_id":128844088,"market_updated_at":1797011014,"station":"Dove Enigma","system":"Colonia","system_id64":3238296097059,"x":-9530.5,"y":-910.28125,"z":19808.125},"distance":16.1253936482958,"profit":3537,"source":{"distance_to_arrival":353,"market_id":128778961,"market_updated_at":1797131834,"station":"Bolden's Enterprise","system":"Tir","system_id64":48996147307082,"x":-9532.9375,"y":-923.4375,"z":19799.125}}],"profit":18306,"total_distance":32.2507872965917},{"average_profit":8783,"hops":[{"commodity":{"destination_commodity":{"buy_price":40290,"demand":1,"sell_price":39200,"supply":1751},"name":"Silver","profit":4931,"source_commodity":{"buy_price":34269,"demand":1,"sell_price":33438,"supply":1132}},"destination":{"distance_to_arrival":319,"market_id":128779473,"market_updated_at":1796977652,"station":"Bascom's Pride","system":"Diggidiggi","system_id64":73110943712417,"x":-9518.34375,"y":-893.09375,"z":19822.90625},"distance":25.7229454354473,"profit":4931,"source":{"distance_to_arrival":1498,"market_id":128844088,"market_updated_at":1797011014,"station":"Dove Enigma","system":"Colonia","system_id64":3238296097059,"x":-9530.5,"y":-910.28125,"z":19808.125}},{"commodity":{"destination_commodity":{"buy_price":0,"demand":6928,"sell_price":64983,"supply":0},"name":"Palladium","profit":12635,"source_commodity":{"buy_price":52348,"demand":1,"sell_price":51587,"supply":126}},"destination":{"distance_to_arrival":1498,"market_id":128844088,"market_updated_at":1797011014,"station":"Dove Enigma","system":"Colonia","system_id64":3238296097059,"x":-9530.5,"y":-910.28125,"z":19808.125},"distance":25.7229454354473,"profit":12635,"source":{"distance_to_arrival":319,"market_id":128779473,"market_updated_at":1796977652,"station":"Bascom's Pride","system":"Diggidiggi","system_id64":73110943712417,"x":-9518.34375,"y":-893.09375,"z":19822.90625}}],"profit":17566,"total_distance":51.4458908708946}]},"state":"completed","status":"ok","updated_at":"2026-12-13T08:16:04"}
""";

    public static byte[] Utf8(string json) => System.Text.Encoding.UTF8.GetBytes(json);
}
