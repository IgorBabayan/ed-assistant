using System.Collections.Concurrent;
using ED.Assistant.Application.Route;
using ED.Assistant.Domain.Route;

namespace ED.Assistant.Tests.Route;

/// <summary>NavRoute.json is followed in the journal folder: plotted, rewritten and cleared.</summary>
public sealed class NavRouteWatchServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ed-route-").FullName;
    private string FilePath => Path.Combine(_folder, NavRouteWatchService.FileName);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task PublishesTheRouteAlreadyThere_ThenTheClear()
    {
        File.WriteAllText(FilePath, NavRouteParserTests.ThreeJumps);
        await using var watcher = new NavRouteWatchService();
        var seen = new ConcurrentQueue<IReadOnlyList<NavRouteEntry>>();
        watcher.RouteChanged += (_, route) => seen.Enqueue(route);

        await watcher.StartAsync(_folder);
        await WaitUntil(() => watcher.Current.Count == 4);

        // Same bytes written again: not news
        File.WriteAllText(FilePath, NavRouteParserTests.ThreeJumps);
        File.WriteAllText(FilePath, """{ "timestamp":"2026-12-04T06:05:00Z", "event":"NavRouteClear", "Route":[] }""");
        await WaitUntil(() => watcher.Current.Count == 0);
        await watcher.StopAsync();

        Assert.Equal(new[] { 4, 0 }, seen.Select(r => r.Count));
    }

    [Fact]
    public void EmptyRouteTwice_IsPublishedOnce()
    {
        using var watcher = new NavRouteWatchService();
        var seen = 0;
        watcher.RouteChanged += (_, _) => seen++;

        watcher.Publish([]);
        Assert.Equal(0, seen);

        watcher.Publish([new NavRouteEntry("Sol", 1, "G", 0, 0, 0), new NavRouteEntry("Sirius", 2, "A", 1, 0, 0)]);
        watcher.Publish([]);
        watcher.Publish([]);
        Assert.Equal(2, seen);
    }

    [Fact]
    public async Task MissingFolder_Throws()
    {
        await using var watcher = new NavRouteWatchService();
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => watcher.StartAsync(Path.Combine(_folder, "missing")));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for NavRoute.json");
            await Task.Delay(20);
        }
    }
}
