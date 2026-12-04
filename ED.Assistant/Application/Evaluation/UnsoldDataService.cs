using System.Diagnostics;
using ED.Assistant.Data.Repository;
using Microsoft.Extensions.DependencyInjection;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Application.Evaluation;

/// <summary>
/// Keeps the unsold organic value in memory: read once at start, then again only when the
/// evaluator table changed (a sample, a sale, a death, an import), never per journal line. Only
/// the Total column of carried rows is read; it is summed here, as SQLite can't sum decimals.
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
			var totals = await repository.AsNoTracking().Select(x => x.Total).ToListAsync(cancellationToken);
			value = totals.Sum();
			lock (_lock)
			{
				if (_value == value)
					return;
				_value = value;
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
