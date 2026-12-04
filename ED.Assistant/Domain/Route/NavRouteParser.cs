using System.Text.Json;

namespace ED.Assistant.Domain.Route;

/// <summary>
/// Reads the plotted route from the UTF-8 bytes of NavRoute.json with a forward-only reader.
/// A cleared route ("NavRouteClear", empty or missing "Route") is a valid, empty route.
/// </summary>
public static class NavRouteParser
{
	private static ReadOnlySpan<byte> Route => "Route"u8;
	private static ReadOnlySpan<byte> StarSystem => "StarSystem"u8;
	private static ReadOnlySpan<byte> SystemAddress => "SystemAddress"u8;
	private static ReadOnlySpan<byte> StarClass => "StarClass"u8;
	private static ReadOnlySpan<byte> StarPos => "StarPos"u8;

	/// <summary>False for an empty file (the game truncates it before writing) or broken JSON.</summary>
	public static bool TryParse(ReadOnlySpan<byte> json, out IReadOnlyList<NavRouteEntry> route)
	{
		route = [];

		if (json.StartsWith("﻿"u8))
			json = json[3..];
		if (json.IsEmpty)
			return false;

		List<NavRouteEntry>? entries = null;
		try
		{
			var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
			if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
				return false;

			while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
			{
				var isRoute = reader.ValueTextEquals(Route);
				reader.Read();
				if (isRoute && reader.TokenType == JsonTokenType.StartArray)
					entries = ReadEntries(ref reader);
				else
					reader.Skip();
			}

			if (reader.TokenType != JsonTokenType.EndObject)
				return false;
		}
		catch (JsonException)
		{
			// Read while the game was writing: the next change notification brings the full file
			return false;
		}

		route = entries ?? (IReadOnlyList<NavRouteEntry>)[];
		return true;
	}

	private static List<NavRouteEntry> ReadEntries(ref Utf8JsonReader reader)
	{
		var entries = new List<NavRouteEntry>();
		while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
		{
			if (reader.TokenType != JsonTokenType.StartObject)
			{
				reader.Skip();
				continue;
			}

			string? name = null, starClass = null;
			long address = 0;
			double x = 0, y = 0, z = 0;
			while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
			{
				if (reader.ValueTextEquals(StarSystem))
				{
					reader.Read();
					name = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
				}
				else if (reader.ValueTextEquals(SystemAddress))
				{
					reader.Read();
					if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt64(out address))
						address = 0;
				}
				else if (reader.ValueTextEquals(StarClass))
				{
					reader.Read();
					starClass = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
				}
				else if (reader.ValueTextEquals(StarPos))
				{
					reader.Read();
					(x, y, z) = ReadPosition(ref reader);
				}
				else
				{
					reader.Read();
					reader.Skip();
				}
			}

			// A system without a name or address can't be matched to the journal
			if (!string.IsNullOrEmpty(name) && address != 0)
				entries.Add(new NavRouteEntry(name, address, starClass ?? string.Empty, x, y, z));
		}
		return entries;
	}

	private static (double X, double Y, double Z) ReadPosition(ref Utf8JsonReader reader)
	{
		if (reader.TokenType != JsonTokenType.StartArray)
		{
			reader.Skip();
			return default;
		}

		Span<double> position = stackalloc double[3];
		var index = 0;
		while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
		{
			if (reader.TokenType == JsonTokenType.Number && index < 3 && reader.TryGetDouble(out var value))
				position[index] = value;
			else
				reader.Skip();
			index++;
		}
		return (position[0], position[1], position[2]);
	}
}
