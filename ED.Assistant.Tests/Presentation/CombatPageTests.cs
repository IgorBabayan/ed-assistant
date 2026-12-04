using System.Xml.Linq;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Presentation.ViewModels.Combat;
using ED.Assistant.Tests.Combat;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Combat page, and the System page's value tile and badge in the XAML.</summary>
public sealed class CombatPageTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private static CombatViewModel Create() => new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

    [Fact]
    public async Task ShowsTheVouchers()
    {
        using var vm = Create();
        var ledger = (await CombatTests.ApplyAsync(CombatTests.Arrived, CombatTests.ShipBounty, CombatTests.Bond)).Combat;

        vm.Apply(ledger, 0);

        Assert.True(vm.Display.HasVouchers);
        Assert.Equal(3, vm.Display.Vouchers.Count);
        Assert.Equal("0.15 M", vm.Display.Bounties);
    }

    [Fact]
    public void WithoutVouchers_SaysSo()
    {
        using var vm = Create();

        vm.Apply(CombatLedger.Empty, 0);

        Assert.False(vm.Display.HasVouchers);
    }

    [Fact]
    public void CombatView_IsShownForItsViewModel()
    {
        var view = Load("Presentation/Views/Combat/CombatView.axaml");
        var app = Load("App/App.axaml");

        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "ListBox"), e => (string?)e.Attribute("ItemsSource") == "{Binding Display.Vouchers}");
        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":CombatViewModel}") == true);
        Assert.Equal("CombatView", template.Elements().Single().Name.LocalName);
    }

    [Fact]
    public void SystemView_ShowsTheValues()
    {
        var bindings = Load("Presentation/Views/System/SystemView.axaml")
            .Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToArray();

        Assert.Contains("{Binding SystemValue}", bindings);
        Assert.Contains("{Binding ValueBadge}", bindings);
        Assert.Contains("{Binding SelectedBody.ScanValue, FallbackValue='-'}", bindings);
        Assert.Contains("{Binding SelectedBody.MappedValue, FallbackValue='-'}", bindings);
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
