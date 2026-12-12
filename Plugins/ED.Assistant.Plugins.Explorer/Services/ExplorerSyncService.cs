using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Journal;
using ED.Assistant.Plugins.Explorer.Valuation;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Plugins.Explorer.Services;

public sealed record ExplorerSyncProgress(int FilesRead, int FilesTotal);

public sealed record ExplorerSyncResult(bool IsInitialImport, string? Folder, int FilesRead,
    int BodiesAdded, int BodiesChanged, string? Error, int DiscoveriesAdded = 0, bool SessionStarted = false)
{
    public bool IsSuccess => Error is null;

    /// <summary>A new session (LoadGame) counts: it takes the "NEW" marks off the last session's planets.</summary>
    public bool HasChanges => BodiesChanged > 0 || DiscoveriesAdded > 0 || SessionStarted;

    public static ExplorerSyncResult Failed(string error, string? folder = null) =>
        new(false, folder, 0, 0, 0, error);
}

/// <summary>
/// Keeps the ExplorerBody table in step with the journals. The first run reads every journal
/// in the folder; later runs continue from the saved cursor (file + byte offset). While the host
/// watches the journal, its live batches (<see cref="IPluginHost.JournalLinesRead"/>) are applied
/// directly, with no file listing or reading; any gap between a batch and the cursor (a new
/// journal file, a missed batch) falls back to reading the files from the cursor.
/// The same lines feed the discovery log; once, for a database that predates it, every journal
/// is read again to build the log from the commander's history.
/// </summary>
public sealed class ExplorerSyncService : IPluginBackgroundService, IDisposable
{
    // Write in batches during the initial import instead of once per journal file
    private const int FlushEveryChanges = 1000;
    private const int FlushEveryFiles = 100;

    private readonly ExplorerDbFactory _dbFactory;
    private readonly IPluginHost _host;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private CancellationToken _lifetime;
    private int _syncRequested;

    // Live batches waiting for the sync loop, and whether one came since the last JournalChanged
    private readonly ConcurrentQueue<PluginJournalBatch> _batches = new();
    private int _batchSinceChange;
    private bool _linesSubscribed;
    private string? _folder;

    // In-memory state, reloaded from the DB after any failure
    private ExplorerJournalProcessor? _processor;

    // A LoadGame was saved by this run: the page re-reads which planets are new
    private bool _sessionStartSaved;
    private DiscoveryRecorder? _discoveries;
    private ExplorerJournalCursor? _cursor;
    private bool _backfillChecked;

    /// <summary>Completes once the plugin's tables exist.</summary>
    public Task Ready => _ready.Task;

    /// <summary>Initial import progress (background thread).</summary>
    public event EventHandler<ExplorerSyncProgress>? Progress;

    /// <summary>Raised (background thread) after a run that changed data, failed, or was the initial import.</summary>
    public event EventHandler<ExplorerSyncResult>? Synced;

    public ExplorerSyncService(ExplorerDbFactory dbFactory, IPluginHost host)
    {
        _dbFactory = dbFactory;
        _host = host;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _lifetime = cancellationToken;

        try
        {
            await using var db = _dbFactory.Create();
            await db.Database.MigrateAsync(cancellationToken);
            await BackfillValuableAsync(db, cancellationToken);
            await RecalculateValuesAsync(db, cancellationToken);
            _ready.TrySetResult();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ready.TrySetException(ex);
            Synced?.Invoke(this, ExplorerSyncResult.Failed($"Database setup failed: {ex.Message}"));
            return;
        }

        // Before the first sync: batches read during the initial import queue up and are
        // skipped afterwards if the import already covered them
        _linesSubscribed = TrySubscribeToLines();
        _host.JournalChanged += OnJournalChanged;
        await SyncAsync(cancellationToken);
    }

    public void Dispose()
    {
        _host.JournalChanged -= OnJournalChanged;
        if (_linesSubscribed)
            UnsubscribeFromLines();
        _gate.Dispose();
    }

    // An older host has no JournalLinesRead: then every change is read from the files, as before
    private bool TrySubscribeToLines()
    {
        try
        {
            SubscribeToLines();
            return true;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    // Separate, not inlined: the missing member is only resolved when this method is compiled
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void SubscribeToLines() => _host.JournalLinesRead += OnLinesRead;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void UnsubscribeFromLines() => _host.JournalLinesRead -= OnLinesRead;

    private void OnLinesRead(object? sender, PluginJournalBatch batch)
    {
        // Only batches with something Explorer reads (or that move the cursor across a file) matter,
        // but every batch moves the cursor, so all are queued; the work happens in the sync loop
        _batches.Enqueue(batch);
        Volatile.Write(ref _batchSinceChange, 1);
        RequestSync();
    }

    private void OnJournalChanged(object? sender, EventArgs e)
    {
        // The batch that caused this change is already queued: no need to read the files.
        // A startup load or manual reload comes without a batch and still reads them.
        if (Interlocked.Exchange(ref _batchSinceChange, 0) == 1)
            return;

        RequestSync();
    }

    /// <summary>Coalesces requests: at most one run waiting behind the one in progress.</summary>
    private void RequestSync()
    {
        if (Interlocked.Exchange(ref _syncRequested, 1) == 1)
            return;

        _ = SyncSafeAsync();
    }

    private async Task SyncSafeAsync()
    {
        try
        {
            await SyncAsync(_lifetime);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Explorer sync failed: {ex}");
        }
    }

    private async Task SyncAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Anything requested from here on needs another run
            Interlocked.Exchange(ref _syncRequested, 0);

            ExplorerSyncResult result;
            try
            {
                // Nothing loaded yet (first run, or after a failure), or no live batch: the files
                result = _processor is null || _cursor is null || _batches.IsEmpty
                    ? await CatchUpAsync(cancellationToken)
                    : await ApplyBatchesAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The DB still matches its saved cursor; the in-memory copy may not
                _processor = null;
                _discoveries = null;
                _cursor = null;
                result = ExplorerSyncResult.Failed(ex.Message);
            }

            if (result.IsSuccess && !_backfillChecked)
                result = await BackfillDiscoveriesAsync(result, cancellationToken);

            if (_sessionStartSaved)
            {
                _sessionStartSaved = false;
                if (result.IsSuccess)
                    result = result with { SessionStarted = true };
            }

            if (result.IsInitialImport || !result.IsSuccess || result.HasChanges)
                Synced?.Invoke(this, result);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Applies the queued live batches that continue the cursor and saves once at the end. A
    /// batch after a gap makes it read the files from the cursor, then carry on with the queue.
    /// </summary>
    private async Task<ExplorerSyncResult> ApplyBatchesAsync(CancellationToken cancellationToken)
    {
        var processor = _processor!;
        var discoveries = _discoveries!;
        int added = 0, changed = 0, filesRead = 0, found = 0;
        string? pendingFile = null;
        long pendingPosition = 0;

        while (_batches.TryDequeue(out var batch))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var cursorFile = pendingFile ?? _cursor?.FileName;
            var cursorPosition = pendingFile is null ? _cursor?.Position ?? 0 : pendingPosition;

            switch (JournalBatchPosition.Decide(cursorFile, cursorPosition, batch))
            {
                case JournalBatchAction.Skip:
                    continue;

                case JournalBatchAction.Apply:
                    foreach (var entry in batch.Entries)
                    {
                        processor.Apply(entry.Event, entry.Line);
                        discoveries.Apply(entry.Event, entry.Line);
                    }
                    pendingFile = batch.FileName;
                    pendingPosition = batch.EndPosition;
                    continue;

                case JournalBatchAction.CatchUp:
                    if (pendingFile is not null)
                        (added, changed, found) = Add((added, changed, found), await FlushAsync(processor, pendingFile, pendingPosition, cancellationToken));
                    pendingFile = null;

                    // The files from the cursor include this batch's lines
                    var caughtUp = await CatchUpAsync(cancellationToken);
                    if (!caughtUp.IsSuccess)
                        return caughtUp;
                    added += caughtUp.BodiesAdded;
                    changed += caughtUp.BodiesChanged;
                    found += caughtUp.DiscoveriesAdded;
                    filesRead += caughtUp.FilesRead;
                    processor = _processor!;
                    discoveries = _discoveries!;
                    continue;
            }
        }

        if (pendingFile is not null)
            (added, changed, found) = Add((added, changed, found), await FlushAsync(processor, pendingFile, pendingPosition, cancellationToken));

        return new ExplorerSyncResult(false, _folder, filesRead, added, changed, null, found);

        static (int Added, int Changed, int Found) Add((int Added, int Changed, int Found) total,
            (int Added, int Updated, int Discoveries) flushed) =>
            (total.Added + flushed.Added, total.Changed + flushed.Added + flushed.Updated, total.Found + flushed.Discoveries);
    }

    private async Task<ExplorerSyncResult> CatchUpAsync(CancellationToken cancellationToken)
    {
        var folder = await _host.GetJournalFolderAsync(cancellationToken);
        _folder = folder;
        if (!Directory.Exists(folder))
            return ExplorerSyncResult.Failed($"Journal folder not found: {folder}", folder);

        if (_processor is null)
        {
            await using var db = _dbFactory.Create();
            _cursor = await db.Cursors.AsNoTracking()
                .SingleOrDefaultAsync(c => c.Id == ExplorerJournalCursor.SingletonId, cancellationToken);
            var existing = await db.Bodies.AsNoTracking().ToListAsync(cancellationToken);
            var sessionStart = ExplorerMeta.ParseDate(await db.Meta.AsNoTracking()
                .Where(m => m.Key == ExplorerMeta.SessionStart)
                .Select(m => m.Value)
                .FirstOrDefaultAsync(cancellationToken));
            _processor = new ExplorerJournalProcessor(existing, sessionStart);
            // Stored with the next save
            if (sessionStart is null && await FindSessionStartAsync(folder, _cursor, cancellationToken) is { } lastLoad)
                _processor.StartSession(lastLoad);
            _discoveries = new DiscoveryRecorder(await db.Discoveries.Select(d => d.Key).ToListAsync(cancellationToken));
        }

        var processor = _processor;
        var discoveries = _discoveries!;
        var isInitial = _cursor is null;

        var files = JournalFiles.List(folder)
            .Where(f => _cursor is null ||
                        string.CompareOrdinal(Path.GetFileName(f), _cursor.FileName) >= 0)
            .ToList();

        if (isInitial)
            Progress?.Invoke(this, new ExplorerSyncProgress(0, files.Count));

        int filesRead = 0, added = 0, changed = 0, found = 0, filesSinceFlush = 0;
        string? lastFile = null;
        long lastPosition = 0;

        for (var i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var name = Path.GetFileName(files[i]);
            var start = string.Equals(_cursor?.FileName, name, StringComparison.Ordinal) ? _cursor!.Position : 0;

            var (lines, position) = await JournalFiles.ReadCompleteLinesAsync(files[i], start, cancellationToken);
            if (position != start)
            {
                foreach (var line in lines)
                {
                    processor.Apply(line);
                    discoveries.Apply(line);
                }

                lastFile = name;
                lastPosition = position;
                filesRead++;
                filesSinceFlush++;
            }

            var isLast = i == files.Count - 1;
            if (lastFile is not null &&
                (isLast || processor.PendingChanges + discoveries.PendingChanges >= FlushEveryChanges ||
                 filesSinceFlush >= FlushEveryFiles))
            {
                var (newRows, updatedRows, newDiscoveries) = await FlushAsync(processor, lastFile, lastPosition, cancellationToken);
                added += newRows;
                changed += newRows + updatedRows;
                found += newDiscoveries;
                filesSinceFlush = 0;
                lastFile = null;
            }

            if (isInitial)
                Progress?.Invoke(this, new ExplorerSyncProgress(i + 1, files.Count));
        }

        return new ExplorerSyncResult(isInitial, folder, filesRead, added, changed, null, found);
    }

    /// <summary>Saves the changed rows, new discoveries and the cursor in one SaveChanges (one transaction).</summary>
    private async Task<(int Added, int Updated, int Discoveries)> FlushAsync(ExplorerJournalProcessor processor,
        string fileName, long position, CancellationToken cancellationToken)
    {
        var (newRows, updatedRows) = processor.GetChanges();
        var discoveries = _discoveries!.TakeNew();

        await using var db = _dbFactory.Create();
        db.Bodies.AddRange(newRows);
        db.Bodies.UpdateRange(updatedRows);
        db.Discoveries.AddRange(discoveries);

        if (processor.IsSessionStartChanged && processor.SessionStart is { } sessionStart)
        {
            var meta = await db.Meta.FindAsync(new object[] { ExplorerMeta.SessionStart }, cancellationToken);
            if (meta is null)
                db.Meta.Add(new ExplorerMeta { Key = ExplorerMeta.SessionStart, Value = ExplorerMeta.Format(sessionStart) });
            else
                meta.Value = ExplorerMeta.Format(sessionStart);
            _sessionStartSaved = true;
        }

        var cursor = await db.Cursors.FindAsync(new object[] { ExplorerJournalCursor.SingletonId }, cancellationToken);
        if (cursor is null)
        {
            cursor = new ExplorerJournalCursor { Id = ExplorerJournalCursor.SingletonId };
            db.Cursors.Add(cursor);
        }

        cursor.FileName = fileName;
        cursor.Position = position;
        cursor.DateUpdated = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);

        processor.AcceptChanges();
        _cursor = new ExplorerJournalCursor
        {
            Id = cursor.Id,
            FileName = fileName,
            Position = position,
            DateUpdated = cursor.DateUpdated
        };

        return (newRows.Count, updatedRows.Count, discoveries.Count);
    }

    /// <summary>
    /// A database that was read before LoadGame was tracked has no session start: the cursor's journal
    /// (the one the game is writing) holds the latest LoadGame. One file, read once.
    /// </summary>
    private static async Task<DateTime?> FindSessionStartAsync(string folder, ExplorerJournalCursor? cursor,
        CancellationToken cancellationToken)
    {
        if (cursor is null || cursor.Position <= 0)
            return null;

        try
        {
            var path = Path.Combine(folder, cursor.FileName);
            if (!File.Exists(path))
                return null;

            var (lines, _) = await JournalFiles.ReadCompleteLinesAsync(path, 0, cancellationToken);
            return ExplorerJournalProcessor.FindSessionStart(lines);
        }
        catch (IOException)
        {
            return null;
        }
    }

    // UPDATE in chunks: well under SQLite's limit on bound parameters
    private const int BackfillChunk = 500;

    /// <summary>
    /// Once per database, before the page reads it: flags the bodies stored before
    /// <see cref="ExplorerBody.IsValuable"/> existed (new scans are flagged as they are read).
    /// Reads only the columns the rule needs; a failure is retried at the next start and never
    /// blocks the page.
    /// </summary>
    internal static async Task<int> BackfillValuableAsync(ExplorerDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            if (await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuableBackfilled, cancellationToken))
                return 0;

            var bodies = await db.Bodies.AsNoTracking()
                .Where(x => !x.IsValuable)
                .Select(x => new { x.Id, x.PlanetClass, x.IsTerraformable, x.MassEm, x.WasDiscovered, x.WasMapped })
                .ToListAsync(cancellationToken);

            var ids = bodies
                .Where(x => ValuablePlanet.Is(x.PlanetClass, x.IsTerraformable, x.MassEm ?? 0,
                    firstDiscoverer: !x.WasDiscovered, firstMapped: !x.WasMapped))
                .Select(x => x.Id)
                .ToArray();

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            foreach (var chunk in ids.Chunk(BackfillChunk))
            {
                await db.Bodies.Where(x => chunk.Contains(x.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsValuable, true), cancellationToken);
            }

            db.Meta.Add(new ExplorerMeta { Key = ExplorerMeta.ValuableBackfilled, Value = DateTime.UtcNow.ToString("O") });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ids.Length;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            Trace.WriteLine($"Explorer valuable planets backfill failed: {ex}");
            return 0;
        }
    }

    /// <summary>
    /// Once per database, before the page reads it: values again the bodies stored with the
    /// Beyond 3.3 table (new scans are valued as they are read). Reads only the columns the formula
    /// needs and writes only the values that changed; a failure is retried at the next start and
    /// never blocks the page.
    /// </summary>
    internal static async Task<int> RecalculateValuesAsync(ExplorerDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            if (await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuesRecalculated, cancellationToken))
                return 0;

            var bodies = await db.Bodies.AsNoTracking()
                .Select(x => new
                {
                    x.Id, x.PlanetClass, x.IsTerraformable, x.MassEm, x.WasDiscovered, x.WasMapped, x.IsMapped,
                    x.IsEfficientMapping, x.Value
                })
                .ToListAsync(cancellationToken);

            var changed = new List<(int Id, long Value)>();
            foreach (var x in bodies)
            {
                var value = BodyValueCatalog.Calculate(x.PlanetClass, x.IsTerraformable, x.MassEm, x.WasDiscovered,
                    x.WasMapped, x.IsMapped, x.IsEfficientMapping);
                if (value != x.Value)
                    changed.Add((x.Id, value));
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            foreach (var chunk in changed.Chunk(BackfillChunk))
            {
                // Stubs: only Value is marked modified, so each UPDATE sets one column
                foreach (var (id, value) in chunk)
                {
                    var stub = new ExplorerBody { Id = id };
                    db.Bodies.Attach(stub);
                    stub.Value = value;
                }

                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
            }

            db.Meta.Add(new ExplorerMeta { Key = ExplorerMeta.ValuesRecalculated, Value = DateTime.UtcNow.ToString("O") });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return changed.Count;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            db.ChangeTracker.Clear();
            Trace.WriteLine($"Explorer values recalculation failed: {ex}");
            return 0;
        }
    }

    /// <summary>
    /// Once per database: an installation older than the discovery log reads every journal again
    /// so the log shows the commander's whole history. The initial import has just read them all,
    /// so it only notes that. A failure is retried at the next start and never fails the sync.
    /// </summary>
    private async Task<ExplorerSyncResult> BackfillDiscoveriesAsync(ExplorerSyncResult result, CancellationToken cancellationToken)
    {
        _backfillChecked = true;
        try
        {
            await using var db = _dbFactory.Create();
            if (await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.DiscoveriesBackfilled, cancellationToken))
                return result;

            var found = new List<ExplorerDiscovery>();
            if (!result.IsInitialImport && _folder is { } folder && Directory.Exists(folder))
            {
                // Its own recorder: the system it tracks while reading old files must not leak into the live one
                var recorder = new DiscoveryRecorder(await db.Discoveries.Select(d => d.Key).ToListAsync(cancellationToken));
                foreach (var file in JournalFiles.List(folder))
                {
                    var (lines, _) = await JournalFiles.ReadCompleteLinesAsync(file, 0, cancellationToken);
                    foreach (var line in lines)
                        recorder.Apply(line);
                    found.AddRange(recorder.TakeNew());
                }
            }

            db.Discoveries.AddRange(found);
            db.Meta.Add(new ExplorerMeta { Key = ExplorerMeta.DiscoveriesBackfilled, Value = DateTime.UtcNow.ToString("O") });
            await db.SaveChangesAsync(cancellationToken);

            // Lines past the cursor were read too: the live recorder must not store them again
            _discoveries?.Remember(found.Select(d => d.Key));
            return found.Count == 0 ? result : result with { DiscoveriesAdded = result.DiscoveriesAdded + found.Count };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.WriteLine($"Explorer discovery backfill failed: {ex}");
            return result;
        }
    }
}
