using System.Diagnostics;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Application.Exobiology;

/// <summary>
/// Each live sample is pinned to the position Status.json gives at that moment; every later
/// position is measured against the pins on the planet's sphere. Status.json changes several times
/// a second while moving, so the hot path allocates nothing and publishes only when the
/// whole-metre distance or the clear state changes. Says "clear to sample" once per sample.
/// </summary>
public sealed class SampleDistanceTracker : ISampleDistanceTracker, IDisposable
{
	private const double DegreesToRadians = Math.PI / 180d;
	private const long UnknownMetres = -1;

	private readonly IStatusWatchService _status;
	private readonly IGenusCatalog? _catalog;
	private readonly VoiceAnnouncer? _voice;
	private readonly Lock _lock = new();

	// Two pins at most: the third sample completes the species
	private readonly List<(double Latitude, double Longitude)> _pins = new(2);
	private (long SystemAddress, int BodyId, string SpeciesId)? _species;
	private string? _pinnedBody;
	private double _radius;
	private GameStatus? _position;

	private SampleProgress? _current;
	private long _publishedMetres = UnknownMetres;
	private bool _publishedClear;
	private bool _clearAnnounced;

	public SampleDistanceTracker(IStatusWatchService status, IGenusCatalog? catalog = null, VoiceAnnouncer? voice = null)
	{
		_status = status;
		_catalog = catalog;
		_voice = voice;
		_position = status.Current;
		_status.StatusChanged += OnStatusChanged;
	}

	public SampleProgress? Current
	{
		get
		{
			lock (_lock)
				return _current;
		}
	}

	public event EventHandler<SampleProgress?>? ProgressChanged;

	public void Dispose() => _status.StatusChanged -= OnStatusChanged;

	public async Task OnSamplesAsync(IEnumerable<SampleAlert> samples, CancellationToken cancellationToken = default)
	{
		foreach (var sample in samples)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var range = sample.Samples >= 3 ? null : await ColonyRangeAsync(sample.SpeciesId, cancellationToken);
			Apply(sample, range);
		}
	}

	/// <summary>One sample with the colony range of its species (null if unknown).</summary>
	internal void Apply(SampleAlert sample, double? colonyRange)
	{
		SampleProgress? clear = null;
		lock (_lock)
		{
			if (sample.Samples >= 3)
			{
				// Species analysed: nothing left to measure
				if (_current is null)
					return;
				Reset();
				ProgressChanged?.Invoke(this, null);
				return;
			}

			var species = (sample.SystemAddress, sample.BodyId, sample.SpeciesId);
			// A first sample, or a sample of another species (the game drops the unfinished one)
			if (sample.Samples <= 1 || _species != species)
				Reset();
			_species = species;

			if (_position is { HasPosition: true } position)
			{
				if (_pins.Count == 0)
				{
					_radius = position.PlanetRadius!.Value;
					_pinnedBody = position.BodyName;
				}
				_pins.Add((position.Latitude!.Value, position.Longitude!.Value));
			}

			_clearAnnounced = false;
			_current = new SampleProgress(sample.Species, sample.SpeciesId, sample.BodyName,
				Math.Clamp(sample.Samples, 1, 2), colonyRange, Nearest(_position));
			Remember(_current.NearestDistance, _current.IsClear);
			ProgressChanged?.Invoke(this, _current);
			clear = AnnounceOnce(_current);
		}

		Announce(clear);
	}

	private void OnStatusChanged(object? sender, GameStatus status)
	{
		SampleProgress? clear;
		lock (_lock)
		{
			_position = status;
			// Not sampling: only remember where we are, for the next sample
			if (_current is null)
				return;

			if (IsOtherBody(status))
			{
				Reset();
				ProgressChanged?.Invoke(this, null);
				return;
			}

			var nearest = Nearest(status);
			var isClear = nearest is { } d && _current.ColonyRange is { } range && d >= range;
			if (Metres(nearest) == _publishedMetres && isClear == _publishedClear)
				return;

			_current = _current with { NearestDistance = nearest };
			Remember(nearest, isClear);
			ProgressChanged?.Invoke(this, _current);
			clear = AnnounceOnce(_current);
		}

		Announce(clear);
	}

	/// <summary>Great-circle distance in metres between two latitude/longitude points.</summary>
	internal static double SurfaceDistance(double latitude1, double longitude1, double latitude2, double longitude2,
		double radius)
	{
		var lat1 = latitude1 * DegreesToRadians;
		var lat2 = latitude2 * DegreesToRadians;
		var sinLat = Math.Sin((lat2 - lat1) / 2);
		var sinLon = Math.Sin((longitude2 - longitude1) * DegreesToRadians / 2);
		var a = sinLat * sinLat + Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon;
		return 2 * radius * Math.Asin(Math.Min(1d, Math.Sqrt(a)));
	}

	private double? Nearest(GameStatus? status)
	{
		if (_pins.Count == 0 || status is not { HasPosition: true } position || IsOtherBody(position))
			return null;

		var nearest = double.MaxValue;
		foreach (var (latitude, longitude) in _pins)
			nearest = Math.Min(nearest, SurfaceDistance(latitude, longitude,
				position.Latitude!.Value, position.Longitude!.Value, _radius));
		return nearest;
	}

	// The game names the body in Status.json; another name means the pins no longer apply
	private bool IsOtherBody(GameStatus status) =>
		status.HasPosition &&
		_pinnedBody is not null &&
		status.BodyName is not null &&
		!string.Equals(_pinnedBody, status.BodyName, StringComparison.OrdinalIgnoreCase);

	private static long Metres(double? distance) => distance is { } d ? (long)Math.Floor(d) : UnknownMetres;

	private void Remember(double? nearest, bool isClear)
	{
		_publishedMetres = Metres(nearest);
		_publishedClear = isClear;
	}

	private SampleProgress? AnnounceOnce(SampleProgress progress)
	{
		if (!progress.IsClear || _clearAnnounced)
			return null;
		_clearAnnounced = true;
		return progress;
	}

	// Outside the lock: the voice may look up templates and queue speech
	private void Announce(SampleProgress? progress)
	{
		if (progress is null || _voice is null)
			return;

		try
		{
			_voice.ClearToSample(progress);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Clear-to-sample announcement failed: {ex}");
		}
	}

	private void Reset()
	{
		_pins.Clear();
		_species = null;
		_pinnedBody = null;
		_radius = 0;
		_current = null;
		_publishedMetres = UnknownMetres;
		_publishedClear = false;
		_clearAnnounced = false;
	}

	private async Task<double?> ColonyRangeAsync(string? speciesId, CancellationToken cancellationToken)
	{
		if (_catalog is null || string.IsNullOrWhiteSpace(speciesId))
			return null;

		try
		{
			var genera = await _catalog.GetByCodexNameAsync(cancellationToken);
			return genera.TryGetValue(speciesId, out var genus) && genus.Distance > 0 ? genus.Distance : null;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Trace.WriteLine($"Colony range lookup failed: {ex}");
			return null;
		}
	}
}
