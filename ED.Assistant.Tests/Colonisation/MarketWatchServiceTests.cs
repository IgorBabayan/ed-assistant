using System.Text;
using ED.Assistant.Application.Colonisation;
using ED.Assistant.Domain.Colonisation;

namespace ED.Assistant.Tests.Colonisation;

/// <summary>Market.json next to the journals: read when the game writes it, once per change.</summary>
public sealed class MarketWatchServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-market-");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task WrittenMarket_IsPublished()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder.FullName, MarketWatchService.FileName), ColonisationMarketTests.MarketJson, new UTF8Encoding(false));
        await using var service = new MarketWatchService();
        var published = new TaskCompletionSource<StationMarket>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.MarketChanged += (_, market) => published.TrySetResult(market);

        // The file the game already wrote is read at start
        await service.StartAsync(_folder.FullName);
        var market = await published.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Abraham Lincoln", market.StationName);
        Assert.Same(market, service.Current);
    }

    [Fact]
    public void Publish_KeepsTheMarket_AndAFailingSubscriberStopsNothing()
    {
        var service = new MarketWatchService();
        service.MarketChanged += (_, _) => throw new InvalidOperationException("subscriber");
        var market = ColonisationMarketTests.Market();

        service.Publish(market);

        Assert.Same(market, service.Current);
    }
}
