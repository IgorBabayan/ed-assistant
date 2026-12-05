using System.Xml.Linq;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Presentation.ViewModels.Colonisation;
using ED.Assistant.Tests.Colonisation;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Colonisation page: sites, the selected one's needs, and the shell showing it.</summary>
public sealed class ColonisationPageTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private static ColonisationViewModel Create() => new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

    [Fact]
    public async Task SelectsTheCurrentSite_AndShowsItsNeeds()
    {
        using var vm = Create();
        var log = (await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot)).Colonisation;

        vm.Apply(log, 720);

        Assert.True(vm.HasProjects);
        Assert.Equal(ColonisationTests.Site, vm.SelectedProject?.MarketId);
        Assert.Equal("600 t", vm.Detail.Remaining);
        Assert.Equal("1 trip of 720 t", vm.Detail.Trips);
    }

    [Fact]
    public void StopsListeningToTheJournal_WhenDisposed()
    {
        var store = new CountingStore();
        var vm = new ColonisationViewModel(new NoopLoader(), store, PageServices.Cache());
        Assert.Equal(1, store.Listeners);

        vm.Dispose();

        Assert.Equal(0, store.Listeners);
    }

    private sealed class CountingStore : IJournalStateStore
    {
        private EventHandler<JournalState>? _changed;

        public int Listeners => _changed?.GetInvocationList().Length ?? 0;

        public JournalState CurrentState { get; private set; } = new();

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

    [Fact]
    public async Task Deliveries_UpdateTheSelectedSite()
    {
        using var vm = Create();
        vm.Apply((await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot)).Colonisation, 720);

        vm.Apply((await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot, ColonisationTests.Delivered)).Colonisation, 720);

        Assert.Equal("430 t", vm.Detail.Remaining);
    }

    [Fact]
    public async Task OpeningAMarket_ShowsWhatItSellsOfTheSelectedSitesNeeds()
    {
        using var vm = Create();
        vm.Apply((await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot)).Colonisation, 720);
        Assert.False(vm.Detail.HasMarket);

        vm.ApplyMarket(ColonisationMarketTests.Market());

        Assert.True(vm.Detail.HasMarket);
        Assert.Equal(2, vm.Detail.MarketRows.Count);

        // Kept across later journal updates
        vm.Apply((await ColonisationTests.ApplyAsync(ColonisationTests.Docked, ColonisationTests.Depot, ColonisationTests.Delivered)).Colonisation, 720);
        Assert.True(vm.Detail.HasMarket);
        Assert.Equal("Buy 250 t", vm.Detail.MarketRows[0].Buy);
    }

    [Fact]
    public void WithoutSites_NothingIsSelected()
    {
        using var vm = Create();

        vm.Apply(ColonisationLog.Empty, 720);

        Assert.False(vm.HasProjects);
        Assert.Null(vm.SelectedProject);
        Assert.False(vm.Detail.HasProject);
    }

    [Fact]
    public void View_IsShownForItsViewModel_WithTheSitesTable()
    {
        var view = Load("Presentation/Views/Colonisation/ColonisationView.axaml");
        var app = Load("App/App.axaml");

        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "ListBox"), e => (string?)e.Attribute("SelectedItem") == "{Binding SelectedProject}");
        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":ColonisationViewModel}") == true);
        Assert.Equal("ColonisationView", template.Elements().Single().Name.LocalName);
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
