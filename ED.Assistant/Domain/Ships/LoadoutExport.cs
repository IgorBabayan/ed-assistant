using System.IO;
using System.IO.Compression;
using System.Text.Json;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Ships;

/// <summary>
/// Links that open the current ship in the outfitting planners. Both take the journal's Loadout
/// event, gzipped and base64url-encoded, in the URL (the format EDMC uses), so nothing is uploaded.
/// </summary>
public static class LoadoutExport
{
	private static readonly JsonSerializerOptions Options = new()
	{
		DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
	};

	public static string EdsyUrl(LoadoutEvent loadout) => "https://edsy.org/#/I=" + Encode(loadout);

	public static string CoriolisUrl(LoadoutEvent loadout) => "https://coriolis.io/import?data=" + Encode(loadout);

	/// <summary>The Loadout event as JSON again, fields the app doesn't read included.</summary>
	public static string Json(LoadoutEvent loadout) => JsonSerializer.Serialize(loadout, Options);

	internal static string Encode(LoadoutEvent loadout)
	{
		ArgumentNullException.ThrowIfNull(loadout);

		var json = JsonSerializer.SerializeToUtf8Bytes(loadout, Options);
		using var buffer = new MemoryStream();
		using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
			gzip.Write(json);

		// base64url, with the padding escaped as the planners expect
		return Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length)
			.Replace('+', '-')
			.Replace('/', '_')
			.Replace("=", "%3D", StringComparison.Ordinal);
	}

	/// <summary>Reads a link's data back: gunzip of the base64url text. Used by the tests.</summary>
	internal static string Decode(string encoded)
	{
		var base64 = encoded.Replace("%3D", "=", StringComparison.Ordinal).Replace('-', '+').Replace('_', '/');
		using var input = new MemoryStream(Convert.FromBase64String(base64));
		using var gzip = new GZipStream(input, CompressionMode.Decompress);
		using var reader = new StreamReader(gzip);
		return reader.ReadToEnd();
	}
}
