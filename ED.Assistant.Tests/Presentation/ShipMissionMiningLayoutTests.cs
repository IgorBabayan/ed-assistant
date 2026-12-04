using System.Xml.Linq;

namespace ED.Assistant.Tests.Presentation;

/// <summary>
/// The Ship, Missions and Mining pages: registered with the shell, laid out like the other pages.
/// Checked on the XAML sources, so no UI thread is needed.
/// </summary>
public sealed class ShipMissionMiningLayoutTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string ProjectFolder = FindProjectFolder();

    public static TheoryData<string, string> Pages() => new()
    {
        { "Presentation/Views/Ships/ShipView.axaml", "ShipViewModel" },
        { "Presentation/Views/Missions/MissionsView.axaml", "MissionsViewModel" },
        { "Presentation/Views/Mining/MiningView.axaml", "MiningViewModel" }
    };

    [Theory]
    [MemberData(nameof(Pages))]
    public void Page_HasTheDesignHeaderAndTiles(string path, string viewModel)
    {
        var view = Load(path);

        Assert.EndsWith(":" + viewModel, (string?)view.Attribute(Xaml + "DataType"));
        Assert.Contains(view.Descendants(Avalonia + "TextBlock"), e => (string?)e.Attribute("Classes") == "ed-page-title");
        Assert.Contains(view.Descendants(Avalonia + "Border"), e => ((string?)e.Attribute("Classes"))?.StartsWith("ed-stat") == true);
        Assert.Contains(view.Descendants(Avalonia + "Border"), e => (string?)e.Attribute("Classes") == "ed-panel");
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void Page_IsShownForItsViewModel(string path, string viewModel)
    {
        var app = Load("App/App.axaml");
        var view = Path.GetFileNameWithoutExtension(path);

        var template = Assert.Single(app.Descendants(Avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":" + viewModel + "}") == true);
        Assert.Equal(view, template.Elements().Single().Name.LocalName);
    }

    [Fact]
    public void Missions_DestinationsCanBeCopied()
    {
        var view = Load("Presentation/Views/Missions/MissionsView.axaml");

        Assert.Contains(view.Descendants(), e => e.Name.LocalName == "CopyableTextBlock" &&
                                                (string?)e.Attribute("Text") == "{Binding DestinationSystem}");
    }

    [Fact]
    public void Ship_OffersBothPlanners()
    {
        var view = Load("Presentation/Views/Ships/ShipView.axaml");
        var commands = view.Descendants(Avalonia + "Button").Select(b => (string?)b.Attribute("Command")).ToArray();

        Assert.Contains("{Binding OpenEdsyCommand}", commands);
        Assert.Contains("{Binding OpenCoriolisCommand}", commands);
    }

    private static XElement Load(string relativePath) => XDocument.Load(Path.Combine(ProjectFolder, relativePath)).Root!;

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
