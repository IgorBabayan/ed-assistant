using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Galnet;

/// <summary>One Galnet article: "05 DEC 3312", its headline and the start of its text.</summary>
/// <param name="Url">The article on elitedangerous.com; null when the feed gave no address.</param>
public sealed record GalnetArticle(string Title, string Date, string Summary, string? Url);

/// <summary>The latest Galnet news, for the dashboard.</summary>
public interface IGalnetNews
{
	/// <summary>Newest first; the last ones fetched (kept on disk) until new ones arrive.</summary>
	IReadOnlyList<GalnetArticle> Articles { get; }

	/// <summary>New articles arrived (raised on a background thread).</summary>
	event EventHandler? Changed;

	/// <summary>Fetches in the background when the last try is old enough; returns at once.</summary>
	void RefreshIfDue();
}

/// <summary>
/// Galnet from Frontier's public feed (the same one elitedangerous.com shows). Fetched at most once
/// an hour, and only while the dashboard asks for it; the articles are kept in galnet.json next to
/// config.json, so the dashboard has news at once after a restart and while offline.
/// </summary>
internal sealed partial class GalnetService : IGalnetNews
{
	internal const string FileName = "galnet.json";
	internal const string FeedUrl = "https://cms.zaonce.net/en-GB/jsonapi/node/galnet_article?sort=-published_at&page[limit]=10";
	internal static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

	private static readonly Lazy<HttpClient> Http = new(() =>
	{
		var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
		client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant");
		return client;
	});

	private readonly Func<CancellationToken, Task<string>> _fetch;
	private readonly string? _cachePath;
	private readonly TimeProvider _time;
	private readonly Lock _lock = new();

	private IReadOnlyList<GalnetArticle>? _articles;
	private DateTimeOffset _lastAttempt = DateTimeOffset.MinValue;
	private bool _fetching;

	public GalnetService(IPathFinder paths)
		: this(ct => Http.Value.GetStringAsync(FeedUrl, ct),
			IOPath.Combine(IOPath.GetDirectoryName(paths.GetConfigPath()) ?? string.Empty, FileName),
			TimeProvider.System)
	{
	}

	internal GalnetService(Func<CancellationToken, Task<string>> fetch, string? cachePath, TimeProvider time)
	{
		_fetch = fetch;
		_cachePath = cachePath;
		_time = time;
	}

	public event EventHandler? Changed;

	public IReadOnlyList<GalnetArticle> Articles
	{
		get
		{
			lock (_lock)
				return _articles ??= LoadCache();
		}
	}

	public void RefreshIfDue()
	{
		lock (_lock)
		{
			_articles ??= LoadCache();
			if (_fetching || _time.GetUtcNow() - _lastAttempt < RefreshInterval)
				return;
			_fetching = true;
			_lastAttempt = _time.GetUtcNow();
		}

		_ = Task.Run(RefreshAsync);
	}

	/// <summary>One fetch; tests await it.</summary>
	internal async Task RefreshAsync()
	{
		try
		{
			var articles = GalnetFeed.Parse(await _fetch(CancellationToken.None).ConfigureAwait(false));
			if (articles.Count == 0)
				return;

			lock (_lock)
			{
				if (_articles is not null && _articles.SequenceEqual(articles))
					return;
				_articles = articles;
			}
			SaveCache(articles);
			Changed?.Invoke(this, EventArgs.Empty);
		}
		catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException)
		{
			// Offline or the feed changed: the last articles stay, the next try is an hour later
			Trace.WriteLine($"Galnet not fetched: {ex.Message}");
		}
		finally
		{
			lock (_lock)
				_fetching = false;
		}
	}

	private IReadOnlyList<GalnetArticle> LoadCache()
	{
		if (_cachePath is null || !File.Exists(_cachePath))
			return [];
		try
		{
			// The file's time is when it was fetched: a restart within the hour doesn't fetch again
			_lastAttempt = new DateTimeOffset(File.GetLastWriteTimeUtc(_cachePath), TimeSpan.Zero);
			return JsonSerializer.Deserialize<List<GalnetArticle>>(File.ReadAllText(_cachePath)) ?? [];
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			Trace.WriteLine($"Galnet cache not read: {ex.Message}");
			return [];
		}
	}

	private void SaveCache(IReadOnlyList<GalnetArticle> articles)
	{
		if (_cachePath is null)
			return;
		try
		{
			var temp = _cachePath + ".tmp";
			File.WriteAllText(temp, JsonSerializer.Serialize(articles));
			File.Move(temp, _cachePath, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Galnet cache not saved: {ex.Message}");
		}
	}
}

/// <summary>Reads Frontier's Galnet feed (JSON:API): headline, in-game date, text without its HTML, address.</summary>
internal static partial class GalnetFeed
{
	internal const string ArticleBaseUrl = "https://www.elitedangerous.com/news/galnet/";
	internal const int SummaryLength = 280;

	public static IReadOnlyList<GalnetArticle> Parse(string json)
	{
		if (JsonNode.Parse(json) is not JsonObject root || root["data"] is not JsonArray data)
			return [];

		var articles = new List<GalnetArticle>(data.Count);
		foreach (var item in data.OfType<JsonObject>())
		{
			var attributes = item["attributes"] as JsonObject ?? item;
			var title = Text(attributes["title"])?.Trim();
			if (string.IsNullOrEmpty(title))
				continue;

			var body = attributes["body"] is JsonObject b ? Text(b["value"]) ?? Text(b["processed"]) : Text(attributes["body"]);
			var date = Text(attributes["field_galnet_date"])?.Trim();
			if (string.IsNullOrEmpty(date) && Text(attributes["published_at"] ?? attributes["created"]) is { } published
			    && DateTimeOffset.TryParse(published, CultureInfo.InvariantCulture,
				    DateTimeStyles.AssumeUniversal, out var at))
				date = at.ToString("dd MMM yyyy", CultureInfo.InvariantCulture).ToUpperInvariant();

			var slug = Text(attributes["field_slug"])?.Trim();
			articles.Add(new GalnetArticle(title, date ?? string.Empty, Summary(body),
				string.IsNullOrEmpty(slug) ? null : ArticleBaseUrl + Uri.EscapeDataString(slug)));
		}
		return articles;
	}

	/// <summary>The text without tags and entities, on one line, cut at a word near <see cref="SummaryLength"/>.</summary>
	internal static string Summary(string? html)
	{
		if (string.IsNullOrWhiteSpace(html))
			return string.Empty;
		var text = Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();
		if (text.Length <= SummaryLength)
			return text;
		var cut = text.LastIndexOf(' ', SummaryLength);
		return text[..(cut > SummaryLength / 2 ? cut : SummaryLength)].TrimEnd(',', ';', ':', ' ') + "…";
	}

	private static string? Text(JsonNode? node) =>
		node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;

	[GeneratedRegex("<[^>]*>")]
	private static partial Regex Tags();

	[GeneratedRegex(@"\s+")]
	private static partial Regex Spaces();
}
