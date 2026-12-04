using ED.Assistant.Application.History;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Session;

namespace ED.Assistant.Tests.History;

/// <summary>Ended sessions are kept in sessions.json, once each, whatever is read again.</summary>
public sealed class SessionHistoryTests : IDisposable
{
    private sealed class Store : IJournalStateStore
    {
        private EventHandler<JournalState>? _changed;
        public JournalState CurrentState { get; private set; } = new();
        public int Listeners => _changed?.GetInvocationList().Length ?? 0;

        public event EventHandler<JournalState>? StateChanged
        {
            add => _changed += value;
            remove => _changed -= value;
        }

        public void Update(JournalState state)
        {
            CurrentState = state;
            _changed?.Invoke(this, state);
        }
    }

    internal static readonly DateTime Login = new(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ed-sessions-" + Guid.NewGuid().ToString("N"));
    private readonly Store _store = new();

    private string FilePath => Path.Combine(_folder, SessionHistory.FileName);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    internal static SessionStats Ended(int day, double hours = 2, long exploration = 100_000_000) =>
        new(Login.AddDays(day), Login.AddDays(day).AddHours(hours)) { ExplorationEarnings = exploration, Jumps = 10 };

    private static JournalState State(IReadOnlyList<SessionStats> past, SessionStats? current = null) =>
        new() { PastSessions = past, Session = current };

    [Fact]
    public async Task EndedSessions_AreKept_NewestFirst_AndWritten()
    {
        var history = new SessionHistory(_store, FilePath);
        var changes = 0;
        history.Changed += (_, _) => changes++;

        _store.Update(State([Ended(0), Ended(1)], Ended(2)));
        await history.Saving;

        Assert.Equal(new[] { Login.AddDays(2), Login.AddDays(1), Login }, history.Sessions.Select(s => s.Start));
        Assert.Equal(1, changes);
        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public async Task TheFile_IsReadBack_ByANewHistory()
    {
        var first = new SessionHistory(_store, FilePath);
        _store.Update(State([Ended(0, exploration: 42)]));
        await first.Saving;
        first.Dispose();

        var second = new SessionHistory(new Store(), FilePath);

        var session = Assert.Single(second.Sessions);
        Assert.Equal(Login, session.Start);
        Assert.Equal(42, session.ExplorationEarnings);
        Assert.Equal(Login.AddHours(2), session.End);
    }

    [Fact]
    public void ReadingTheSameJournalsAgain_ChangesNothing()
    {
        var history = new SessionHistory(_store, FilePath);
        var changes = 0;
        history.Changed += (_, _) => changes++;

        _store.Update(State([Ended(0)]));
        _store.Update(State([Ended(0)]));

        Assert.Single(history.Sessions);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ASessionReadFurther_IsReplaced()
    {
        var history = new SessionHistory(_store, FilePath);

        _store.Update(State([], Ended(0, hours: 1)));
        _store.Update(State([Ended(0, hours: 3)]));

        Assert.Equal(Login.AddHours(3), Assert.Single(history.Sessions).End);
    }

    [Fact]
    public void RunningAndVeryShortSessions_AreNotKept()
    {
        var history = new SessionHistory(_store, FilePath);

        _store.Update(State([Ended(0, hours: 0.01)], new SessionStats(Login.AddDays(1))));

        Assert.Empty(history.Sessions);
    }

    [Fact]
    public void SameState_IsSkipped()
    {
        var history = new SessionHistory(_store, FilePath);
        var changes = 0;
        history.Changed += (_, _) => changes++;
        var state = State([Ended(0)]);

        history.Record(state);
        history.Record(state.CreateSnapshot());

        Assert.Equal(1, changes);
    }

    [Fact]
    public void StateAlreadyLoaded_IsRecordedAtStart()
    {
        _store.Update(State([Ended(0)]));

        var history = new SessionHistory(_store, FilePath);

        Assert.Single(history.Sessions);
    }

    [Fact]
    public void BrokenFile_StartsEmpty()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ not json");

        var history = new SessionHistory(_store, FilePath);

        Assert.Empty(history.Sessions);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var history = new SessionHistory(_store, FilePath);
        Assert.Equal(1, _store.Listeners);

        history.Dispose();

        Assert.Equal(0, _store.Listeners);
    }
}
