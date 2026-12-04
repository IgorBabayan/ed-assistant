using System.Diagnostics;
using ED.Assistant.Data.Repository;
using Microsoft.Extensions.DependencyInjection;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Application.Evaluation;

/// <summary>
/// Keeps the unsold organic value in memory: read once at start, then again only when the
/// evaluator table changed (a sample, a sale, a death, an import), never per journal line. Only
/// the date and Total columns of carried rows are read; they are summed here, as SQLite can't sum
/// decimals. The carried rows are few, so they are kept sorted by date for the session's share.
/// </summary>
internal sealed class UnsoldDataService : IUnsoldDataService, IDisposable
{
	private readonly IServiceScopeFactory _scopeFactory;
	private readonly IEvaluatorSyncService _sync;
	private readonly IEvaluatorImportService _import;
	private readonly SemaphoreSlim _gate = new(1, 1);
	// A decimal is wider than an atomic write: read and written under the lock
	private readonly Lock _lock = new();
	private decimal? _value;
	private CarriedSample[] _carried = [];

	public UnsoldDataService(IServiceScopeFactory scopeFactory, IEvaluatorSyncService sync, IEvaluatorImportService import)
	{
		_scopeFactory = scopeFactory;
		_sync = sync;
		_import = import;
		_sync.DataChanged += OnDataChanged;
		_import.Imported += OnImported;
	}

	public decimal? UnsoldOrganicValue
	{
		get
		{
			lock (_lock)
				return _value;
		}
	}

	public decimal CollectedSince(DateTime start)
	{
		lock (_lock)
		{
			// Sorted by date: walk back from the newest until the session start
			var total = 0m;
			for (var i = _carried.Length - 1; i >= 0 && _carried[i].Taken >= start; i--)
				total += _carried[i].Total;
			return total;
		}
	}

	public event EventHandler? Changed;

	public async Task RefreshAsync(CancellationToken cancellationToken = default)
	{
		await _gate.WaitAsync(cancellationToken);
		decimal value;
		try
		{
			using var scope = _scopeFactory.CreateScope();
			var repository = scope.ServiceProvider.GetRequiredService<IRepository<EvaluatorEntity>>();
			// The query filter keeps this to carried rows (not sold, not lost)
			var rows = await repository.AsNoTracking()
				.Select(x => new { x.DateCreation, x.Total })
				.ToListAsync(cancellationToken);

			var carried = new CarriedSample[rows.Count];
			value = 0m;
			for (var i = 0; i < carried.Length; i++)
			{
				carried[i] = new CarriedSample(rows[i].DateCreation, rows[i].Total);
				value += rows[i].Total;
			}
			Array.Sort(carried, static (a, b) => a.Taken.CompareTo(b.Taken));

			lock (_lock)
			{
				// A sale and a new sample of the same worth keep the total but change the session's share
				if (_value == value && _carried.AsSpan().SequenceEqual(carried))
					return;
				_value = value;
				_carried = carried;
			}
		}
		finally
		{
			_gate.Release();
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	public void Dispose()
	{
		_sync.DataChanged -= OnDataChanged;
		_import.Imported -= OnImported;
		_gate.Dispose();
	}

	private void OnDataChanged(object? sender, EventArgs e) => _ = RefreshSafeAsync();

	private void OnImported(object? sender, EvaluatorImportResult e) => _ = RefreshSafeAsync();

	private readonly record struct CarriedSample(DateTime Taken, decimal Total);

	private async Task RefreshSafeAsync()
	{
		try
		{
			await RefreshAsync();
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Unsold value refresh failed: {ex}");
		}
	}
}
