using System.Xml.Linq;
using ED.Assistant.Application.Engineering;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Ranks;
using ED.Assistant.Presentation.ViewModels.Engineers;
using ED.Assistant.Tests.Engineering;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Engineers &amp; ranks page, and the shell showing it.</summary>
public sealed class EngineersPageTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private sealed class PlanStore(params EngineeringGoal[] goals) : IEngineeringPlanStore
    {
        public IReadOnlyList<EngineeringGoal> Goals { get; private set; } = goals;
        public int Listeners => Changed?.GetInvocationList().Length ?? 0;
        public event EventHandler? Changed;

        public IReadOnlyList<EngineeringGoal> Load() => Goals;

        public void Save(IReadOnlyList<EngineeringGoal> goals)
        {
            Goals = goals;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static EngineersViewModel Create(PlanStore plan) =>
        new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), plan);

    [Fact]
    public async Task ShowsShipEngineers_ThenOnFootOnes()
    {
        var plan = new PlanStore(EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", 5, 1));
        using var vm = Create(plan);
        var state = await EngineersAndRanksTests.ApplyAsync(EngineersAndRanksTests.EngineersAtLogin, EngineersAndRanksTests.RanksAtLogin);

        vm.Apply(state.CommanderRanks, state.Engineers, plan.Load());

        Assert.True(vm.Display.HasEngineers);
        Assert.Equal("Felicity Farseer", vm.Engineers[0].Name);
        Assert.Equal("1 of 1 ready", vm.Display.PlanReady);

        vm.ShowOnFootEngineersCommand.Execute(null);
        Assert.True(vm.ShowOnFoot);
        Assert.Equal("Domino Green", vm.Engineers[0].Name);
        Assert.All(vm.Engineers, e => Assert.Equal(string.Empty, e.Planned));

        vm.ShowShipCommand.Execute(null);
        Assert.Equal("Felicity Farseer", vm.Engineers[0].Name);
    }

    [Fact]
    public void WithoutAJournal_ListsTheEngineers_AsNotMet()
    {
        using var vm = Create(new PlanStore());

        vm.Apply(CommanderRanks.Empty, EngineerRoster.Empty, []);

        Assert.False(vm.Display.HasRanks);
        Assert.Equal(25, vm.Engineers.Count);
    }

    [Fact]
    public void FollowsThePlan_AndStopsOnDispose()
    {
        var plan = new PlanStore();
        var vm = Create(plan);
        Assert.Equal(1, plan.Listeners);

        vm.Dispose();

        Assert.Equal(0, plan.Listeners);
    }

    [Fact]
    public void View_IsShownForItsViewModel()
    {
        var view = Load("Presentation/Views/Engineers/EngineersView.axaml");
        var app = Load("App/App.axaml");

        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "ListBox"), e => (string?)e.Attribute("ItemsSource") == "{Binding Engineers}");
        Assert.Contains(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Display.Ranks}");
        Assert.Contains(view.Descendants(Avalonia + "ItemsControl"), e => (string?)e.Attribute("ItemsSource") == "{Binding Display.Reputation}");
        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":EngineersViewModel}") == true);
        Assert.Equal("EngineersView", template.Elements().Single().Name.LocalName);
    }

    [Fact]
    public void EngineeringPage_ShowsWhoCraftsEachGoal()
    {
        var view = Load("Presentation/Views/Engineering/EngineeringView.axaml");

        var line = Assert.Single(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Text") == "{Binding Engineers}");
        Assert.Equal("{Binding IsEngineerReady}", (string?)line.Attribute("Classes.ready"));
        Assert.Equal("{Binding HasEngineers}", (string?)line.Attribute("IsVisible"));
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
