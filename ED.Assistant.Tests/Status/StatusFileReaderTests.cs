using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Tests.Status;

/// <summary>The game rewrites Status.json constantly: only real changes reach the parser.</summary>
public sealed class StatusFileReaderTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ed-status-").FullName;
    private string Path => System.IO.Path.Combine(_folder, StatusWatchService.FileName);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Status(double latitude) =>
        $$"""{ "timestamp":"2026-12-03T21:15:02Z", "event":"Status", "Flags":2097152, "Latitude":{{latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}}, "Longitude":2.0, "PlanetRadius":1000000.0, "BodyName":"A 1" }""";

    [Fact]
    public void MissingFile_IsNotAStatus()
        => Assert.False(new StatusFileReader().TryReadChanged(Path, out _));

    [Fact]
    public void SameContent_IsReportedOnce_UntilItChanges()
    {
        var reader = new StatusFileReader();

        File.WriteAllText(Path, Status(1.5));
        Assert.True(reader.TryReadChanged(Path, out var first));
        Assert.Equal(1.5, first.Latitude);

        File.WriteAllText(Path, Status(1.5));
        Assert.False(reader.TryReadChanged(Path, out _));

        File.WriteAllText(Path, Status(1.75));
        Assert.True(reader.TryReadChanged(Path, out var moved));
        Assert.Equal(1.75, moved.Latitude);

        reader.Reset();
        Assert.True(reader.TryReadChanged(Path, out _));
    }

    [Fact]
    public void TruncatedOrHalfWritten_IsSkipped_AndTheLastGoodContentKept()
    {
        var reader = new StatusFileReader();
        File.WriteAllText(Path, Status(1.5));
        Assert.True(reader.TryReadChanged(Path, out _));

        File.WriteAllText(Path, "");
        Assert.False(reader.TryReadChanged(Path, out _));

        File.WriteAllText(Path, Status(1.5)[..40]);
        Assert.False(reader.TryReadChanged(Path, out _));

        // Back to the content seen before the broken writes: nothing new
        File.WriteAllText(Path, Status(1.5));
        Assert.False(reader.TryReadChanged(Path, out _));
    }

    [Fact]
    public void LargerFile_GrowsTheBuffer()
    {
        var reader = new StatusFileReader();
        var padding = new string(' ', 10_000);
        File.WriteAllText(Path, Status(3).Replace("\"event\"", padding + "\"event\""));

        Assert.True(reader.TryReadChanged(Path, out var status));
        Assert.Equal(3, status.Latitude);
    }

    [Fact]
    public async Task Watcher_PublishesTheFileAlreadyThere_AndLaterChanges()
    {
        File.WriteAllText(Path, Status(1.5));
        await using var watcher = new StatusWatchService();
        var seen = new System.Collections.Concurrent.ConcurrentQueue<GameStatus>();
        watcher.StatusChanged += (_, s) => seen.Enqueue(s);

        await watcher.StartAsync(_folder);
        await WaitUntil(() => seen.Count >= 1);
        Assert.Equal(1.5, watcher.Current?.Latitude);

        File.WriteAllText(Path, Status(2.5));
        await WaitUntil(() => watcher.Current?.Latitude == 2.5);

        await watcher.StopAsync();
        Assert.All(seen, s => Assert.True(s.HasPosition));
    }

    [Fact]
    public async Task Watcher_MissingFolder_Throws()
    {
        await using var watcher = new StatusWatchService();
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            watcher.StartAsync(System.IO.Path.Combine(_folder, "missing")));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for Status.json");
            await Task.Delay(20);
        }
    }
}
