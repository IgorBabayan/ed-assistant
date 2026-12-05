using System.Xml.Linq;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.History;
using ED.Assistant.Domain.Carriers;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Session;
using ED.Assistant.Presentation.ViewModels.Carriers;
using ED.Assistant.Presentation.ViewModels.History;
using ED.Assistant.Tests.Carriers;
using ED.Assistant.Tests.History;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Sessions and Carrier pages: what they show, and that the shell shows them.</summary>
public sealed class HistoryCarrierPagesTests
{
    private sealed class FakeHistory : ISessionHistory
    {
        public IReadOnlyList<SessionStats> Sessions { get; set; } = [];
        public event EventHandler? Changed;
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;
    }

    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void Sessions_ShowTheHistory()
    {
        var history = new FakeHistory();
        using var vm = new SessionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), history);

        vm.Apply([SessionHistoryTests.Ended(1), SessionHistoryTests.Ended(0)], null, SessionHistoryTests.Login.AddDays(3));

        Assert.True(vm.Display.HasSessions);
        Assert.Equal(2, vm.Display.Rows.Count);
        Assert.Equal("4 h 0 m", vm.Display.TimePlayed);
        Assert.Equal("200 M", vm.Display.Earned);
    }

    [Fact]
    public void Sessions_StopListeningWhenDisposed()
    {
        var history = new FakeHistory();
        var vm = new SessionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), history);
        Assert.Equal(1, history.Listeners);

        vm.Dispose();

        Assert.Equal(0, history.Listeners);
    }

    private sealed class FakeUnsold(decimal collected) : IUnsoldDataService
    {
        public decimal? UnsoldOrganicValue => collected;
        public decimal CollectedSince(DateTime start) => collected;
        public event EventHandler? Changed;
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public void Sessions_ShowTheSamplesStillCarried_ForTheSessionPlayed()
    {
        var unsold = new FakeUnsold(25_000_000m);
        using var vm = new SessionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), new FakeHistory(), unsold);

        vm.Apply([], new SessionStats(SessionHistoryTests.Login), SessionHistoryTests.Login.AddHours(1), ExplorationLedger.Empty);

        Assert.Equal("25 M", vm.Display.Rows[0].Organic);
        Assert.Equal("25 M unsold", vm.Display.Rows[0].Unsold);
        Assert.Equal("25 M", vm.Display.Earned);
    }

    [Fact]
    public void Sessions_ListenToTheCarriedSamples_UntilDisposed()
    {
        var unsold = new FakeUnsold(0);
        var vm = new SessionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), new FakeHistory(), unsold);
        Assert.Equal(1, unsold.Listeners);

        vm.Dispose();

        Assert.Equal(0, unsold.Listeners);
    }

    [Fact]
    public void Carrier_ShowsTheCarrier()
    {
        using var vm = new CarrierViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        var carrier = new FleetCarrier { Id = 1, Callsign = "X9X-9XX", System = "Sol", Fuel = 500 };

        vm.Apply(carrier, CarrierTests.Requested);

        Assert.True(vm.Display.HasCarrier);
        Assert.Equal("X9X-9XX", vm.Display.Title);
        Assert.Equal("Sol", vm.Display.Location);
        Assert.Equal("500 / 1,000 t", vm.Display.Fuel);
    }

    [Fact]
    public void Carrier_WithoutOne_SaysHowToGetIt()
    {
        using var vm = new CarrierViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

        vm.Apply(null, CarrierTests.Requested);

        Assert.False(vm.Display.HasCarrier);
        Assert.Contains("management screen", vm.Display.Subtitle);
    }

    [Theory]
    [InlineData("Presentation/Views/History/SessionsView.axaml", "SessionsViewModel")]
    [InlineData("Presentation/Views/Carriers/CarrierView.axaml", "CarrierViewModel")]
    public void Page_HasTheDesignLayout_AndIsShownForItsViewModel(string path, string viewModel)
    {
        var view = Load(path);
        var app = Load("App/App.axaml");

        Assert.EndsWith(":" + viewModel, (string?)view.Attribute(Xaml + "DataType"));
        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "Border"), e => ((string?)e.Attribute("Classes"))?.StartsWith("ed-stat") == true);
        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":" + viewModel + "}") == true);
        Assert.Equal(Path.GetFileNameWithoutExtension(path), template.Elements().Single().Name.LocalName);
    }

    [Fact]
    public void Sessions_UseAVirtualizedTable()
    {
        var view = Load("Presentation/Views/History/SessionsView.axaml");

        Assert.Contains(view.Descendants(Avalonia + "ListBox"), e => (string?)e.Attribute("Classes") == "ed-table" &&
                                                                     (string?)e.Attribute("ItemsSource") == "{Binding Display.Rows}");
    }

    private static XElement Load(string relativePath) => XDocument.Load(Path.Combine(FindProjectFolder(), relativePath)).Root!;

    private static string FindProjectFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "ED.Assistant");
            if (File.Exists(Path.Combine(project, "ED.Assistant.csproj")))
                return project;
        }

        throw new DirectoryNotFoundException("ED.Assistant project folder not found above the test output folder");
    }
}
