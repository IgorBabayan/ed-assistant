using System.Xml.Linq;
using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Presentation.ViewModels.Powerplay;
using ED.Assistant.Tests.Inventory;
using ED.Assistant.Tests.Powerplay;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Powerplay page, and the shell showing it.</summary>
public sealed class PowerplayPageTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";

    private static PowerplayViewModel Create() => new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

    [Fact]
    public async Task ShowsThePledge()
    {
        using var vm = Create();
        var status = (await PowerplayTests.ApplyAsync(PowerplayTests.Status, PowerplayTests.Fortified)).Powerplay;

        vm.Apply(status, PowerplayTests.Login);

        Assert.True(vm.Display.IsPledged);
        Assert.Equal("Rank 6", vm.Display.Rank);
        Assert.True(vm.Display.HasSystem);
    }

    [Fact]
    public void NotPledged_SaysSo()
    {
        using var vm = Create();

        vm.Apply(PowerplayStatus.Empty, PowerplayTests.Login);

        Assert.False(vm.Display.IsPledged);
        Assert.Equal("Not pledged", vm.Display.Power);
    }

    [Fact]
    public void View_IsShownForItsViewModel()
    {
        var view = Load("Presentation/Views/Powerplay/PowerplayView.axaml");
        var app = Load("App/App.axaml");

        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "ProgressBar"), e => (string?)e.Attribute("Value") == "{Binding Display.RankProgress}");
        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":PowerplayViewModel}") == true);
        Assert.Equal("PowerplayView", template.Elements().Single().Name.LocalName);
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
