using System.Net.Http;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Application.Galnet;
using ED.Assistant.Presentation.ViewModels.Dashboard;
using ED.Assistant.Presentation.ViewModels.Shell;
using ED.Assistant.Tests.Inventory;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.Dashboard;

/// <summary>Galnet: reading Frontier's feed, fetching at most hourly with a cache, the dashboard strip.</summary>
public sealed class GalnetTests : IDisposable
{
    internal const string Feed = """
        {"jsonapi":{"version":"1.0"},"data":[
          {"type":"node--galnet_article","id":"a1","attributes":{"title":"Thargoid Activity Increases ","field_galnet_date":"05 DEC 3312","published_at":"2026-12-05T09:00:00+00:00",
           "body":{"value":"<p>Reports from the <em>Pleiades</em> &amp; beyond.</p>\n<p>More soon.</p>","format":"basic_html"},"field_slug":"thargoid-activity-increases"}},
          {"type":"node--galnet_article","id":"a2","attributes":{"title":"Weekly Powerplay Update","published_at":"2026-12-04T09:00:00+00:00","body":{"value":"Short text."}}},
          {"type":"node--galnet_article","id":"a3","attributes":{"title":"","body":{"value":"No headline: skipped"}}}
        ]}
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-galnet-");
    private readonly ManualTime _time = new(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _folder.Delete(recursive: true);

    private string CachePath => Path.Combine(_folder.FullName, GalnetService.FileName);

    [Fact]
    public void Feed_GivesHeadlineDateTextAndAddress()
    {
        var articles = GalnetFeed.Parse(Feed);

        Assert.Equal(2, articles.Count);
        var first = articles[0];
        Assert.Equal("Thargoid Activity Increases", first.Title);
        Assert.Equal("05 DEC 3312", first.Date);
        Assert.Equal("Reports from the Pleiades & beyond. More soon.", first.Summary);
        Assert.Equal("https://www.elitedangerous.com/news/galnet/thargoid-activity-increases", first.Url);

        // No in-game date: the publishing date
        Assert.Equal("04 DEC 2026", articles[1].Date);
        Assert.Null(articles[1].Url);
    }

    [Fact]
    public void Feed_Unexpected_IsEmpty()
    {
        Assert.Empty(GalnetFeed.Parse("""{"errors":[]}"""));
        Assert.Empty(GalnetFeed.Parse("[]"));
    }

    [Fact]
    public void Summary_IsCutAtAWord()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 200));

        var summary = GalnetFeed.Summary(text);

        Assert.True(summary.Length <= GalnetFeed.SummaryLength + 1);
        Assert.EndsWith("word…", summary);
    }

    [Fact]
    public async Task Fetches_AtMostHourly_AndKeepsTheArticles()
    {
        var fetches = 0;
        var service = new GalnetService(_ => { fetches++; return Task.FromResult(Feed); }, CachePath, _time);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.RefreshIfDue();
        await WaitForAsync(() => changes == 1);
        service.RefreshIfDue(); // within the hour
        _time.Now += TimeSpan.FromMinutes(30);
        service.RefreshIfDue();

        Assert.Equal(1, fetches);
        Assert.Equal(2, service.Articles.Count);
        Assert.True(File.Exists(CachePath));

        // A restart reads the kept articles without fetching
        var restarted = new GalnetService(_ => throw new HttpRequestException("offline"), CachePath, _time);
        Assert.Equal("Thargoid Activity Increases", restarted.Articles[0].Title);
    }

    [Fact]
    public async Task Offline_KeepsTheLastArticles()
    {
        await File.WriteAllTextAsync(CachePath, """[{"Title":"Old news","Date":"01 DEC 3312","Summary":"","Url":null}]""");
        File.SetLastWriteTimeUtc(CachePath, new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc));
        var service = new GalnetService(_ => throw new HttpRequestException("offline"), CachePath, _time);

        await service.RefreshAsync();

        Assert.Equal("Old news", Assert.Single(service.Articles).Title);
    }

    [Fact]
    public async Task SameArticles_AreNotAnnouncedAgain()
    {
        var service = new GalnetService(_ => Task.FromResult(Feed), CachePath, _time);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        await service.RefreshAsync();
        await service.RefreshAsync();

        Assert.Equal(1, changes);
    }

    [Fact]
    public void Dashboard_PagesThroughTheNews_AndOpensTheArticle()
    {
        var urls = new RecordingUrls();
        using var vm = new DashboardViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(),
            new JournalSessionViewModel(null!, null!, null!, null!), urls: urls);
        Assert.False(vm.HasNews);

        vm.ShowNews(GalnetFeed.Parse(Feed), keepPlace: false);

        Assert.True(vm.HasNews);
        Assert.Equal("1 / 2", vm.NewsPosition);
        Assert.True(vm.OpenNewsCommand.CanExecute(null));
        vm.OpenNewsCommand.Execute(null);
        Assert.Equal(new[] { "https://www.elitedangerous.com/news/galnet/thargoid-activity-increases" }, urls.Opened);

        vm.NextNewsCommand.Execute(null);
        Assert.Equal("Weekly Powerplay Update", vm.News!.Title);
        Assert.False(vm.OpenNewsCommand.CanExecute(null)); // no address
        vm.NextNewsCommand.Execute(null);
        Assert.Equal("1 / 2", vm.NewsPosition); // wraps around
        vm.PreviousNewsCommand.Execute(null);
        Assert.Equal("2 / 2", vm.NewsPosition);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    private sealed class RecordingUrls : IUrlLauncher
    {
        public List<string> Opened { get; } = [];

        public bool Open(string url)
        {
            Opened.Add(url);
            return true;
        }
    }
}
