using System.Globalization;
using System.Text.Json;

namespace ED.Assistant.Domain.Status;

/// <summary>
/// Reads <see cref="GameStatus"/> straight from the UTF-8 bytes of Status.json with a forward-only
/// reader: no DOM, no reflection, two string allocations at most (the body name and the target's). Of the
/// nested objects only Fuel.FuelMain and Destination.Name are read; the others (Pips...) are skipped.
/// </summary>
public static class GameStatusParser
{
	private static ReadOnlySpan<byte> Timestamp => "timestamp"u8;
	private static ReadOnlySpan<byte> Flags => "Flags"u8;
	private static ReadOnlySpan<byte> Flags2 => "Flags2"u8;
	private static ReadOnlySpan<byte> Latitude => "Latitude"u8;
	private static ReadOnlySpan<byte> Longitude => "Longitude"u8;
	private static ReadOnlySpan<byte> PlanetRadius => "PlanetRadius"u8;
	private static ReadOnlySpan<byte> BodyName => "BodyName"u8;
	private static ReadOnlySpan<byte> Fuel => "Fuel"u8;
	private static ReadOnlySpan<byte> FuelMain => "FuelMain"u8;
	private static ReadOnlySpan<byte> GuiFocus => "GuiFocus"u8;
	private static ReadOnlySpan<byte> Destination => "Destination"u8;
	private static ReadOnlySpan<byte> Name => "Name"u8;

	/// <summary>False for an empty file (the game truncates it before writing) or broken JSON.</summary>
	public static bool TryParse(ReadOnlySpan<byte> json, out GameStatus status)
	{
		status = default;

		// The game writes a UTF-8 BOM on some platforms
		if (json.StartsWith("\uFEFF"u8))
			json = json[3..];

		if (json.IsEmpty)
			return false;

		DateTimeOffset timestamp = default;
		uint flags = 0, flags2 = 0;
		double? latitude = null, longitude = null, radius = null, fuel = null;
		string? body = null, destination = null;
		var focus = 0;

		try
		{
			var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
				return false;

			while (reader.Read())
			{
				if (reader.TokenType == JsonTokenType.EndObject)
					break;
				if (reader.TokenType != JsonTokenType.PropertyName)
					return false;

				if (reader.ValueTextEquals(Flags))
					flags = ReadUInt(ref reader);
				else if (reader.ValueTextEquals(Flags2))
					flags2 = ReadUInt(ref reader);
				else if (reader.ValueTextEquals(Latitude))
					latitude = ReadDouble(ref reader);
				else if (reader.ValueTextEquals(Longitude))
					longitude = ReadDouble(ref reader);
				else if (reader.ValueTextEquals(PlanetRadius))
					radius = ReadDouble(ref reader);
				else if (reader.ValueTextEquals(BodyName))
					body = ReadString(ref reader);
				else if (reader.ValueTextEquals(Timestamp))
					timestamp = ReadTimestamp(ref reader);
				else if (reader.ValueTextEquals(Fuel))
					fuel = ReadFuelMain(ref reader);
				else if (reader.ValueTextEquals(GuiFocus))
					focus = (int)Math.Min(ReadUInt(ref reader), int.MaxValue);
				else if (reader.ValueTextEquals(Destination))
					destination = ReadDestinationName(ref reader);
				else
				{
					reader.Read();
					reader.Skip();
				}
			}
		}
		catch (JsonException)
		{
			// Read while the game was writing: the next change notification brings the full file
			return false;
		}

		status = new GameStatus(timestamp, flags, flags2, latitude, longitude, radius,
			string.IsNullOrWhiteSpace(body) ? null : body, fuel, focus,
			string.IsNullOrWhiteSpace(destination) ? null : destination);
		return true;
	}

	/// <summary>Moves to the value; an unexpected object or array is skipped whole.</summary>
	private static bool NextScalar(ref Utf8JsonReader reader)
	{
		reader.Read();
		if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
			return true;
		reader.Skip();
		return false;
	}

	/// <summary>"Fuel":{ "FuelMain":15.1, "FuelReservoir":0.38 }: the main tank only.</summary>
	private static double? ReadFuelMain(ref Utf8JsonReader reader)
	{
		reader.Read();
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			reader.Skip();
			return null;
		}

		double? main = null;
		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			if (reader.ValueTextEquals(FuelMain))
				main = ReadDouble(ref reader);
			else
			{
				reader.Read();
				reader.Skip();
			}
		}
		return main;
	}

	/// <summary>"Destination":{ "System":1, "Body":5, "Name":"Sol 3" }: the name only.</summary>
	private static string? ReadDestinationName(ref Utf8JsonReader reader)
	{
		reader.Read();
		if (reader.TokenType != JsonTokenType.StartObject)
		{
			reader.Skip();
			return null;
		}

		string? name = null;
		while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
		{
			if (reader.ValueTextEquals(Name))
				name = ReadString(ref reader);
			else
			{
				reader.Read();
				reader.Skip();
			}
		}
		return name;
	}

	private static uint ReadUInt(ref Utf8JsonReader reader)
	{
		if (!NextScalar(ref reader))
			return 0;
		return reader.TokenType == JsonTokenType.Number && reader.TryGetUInt32(out var value) ? value : 0;
	}

	private static double? ReadDouble(ref Utf8JsonReader reader)
	{
		if (!NextScalar(ref reader))
			return null;
		return reader.TokenType == JsonTokenType.Number && reader.TryGetDouble(out var value) && double.IsFinite(value)
			? value
			: null;
	}

	private static string? ReadString(ref Utf8JsonReader reader)
	{
		if (!NextScalar(ref reader))
			return null;
		return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
	}

	private static DateTimeOffset ReadTimestamp(ref Utf8JsonReader reader)
	{
		if (!NextScalar(ref reader) || reader.TokenType != JsonTokenType.String)
			return default;
		if (reader.TryGetDateTimeOffset(out var value))
			return value;
		return DateTimeOffset.TryParse(reader.GetString(), CultureInfo.InvariantCulture,
			DateTimeStyles.AssumeUniversal, out value) ? value : default;
	}
}
