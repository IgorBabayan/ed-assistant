using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Presentation.Converters;
using ED.Assistant.Presentation.ViewModels.Dashboard;
using ED.Assistant.Presentation.ViewModels.Shell;
using Material.Icons;

namespace ED.Assistant.Tests.Presentation;

public sealed class ShellViewModelsTests
{
    [Theory]
    [InlineData(1, 0, 0, "ED Assistant v1.0.0")]
    [InlineData(2, 3, 14, "ED Assistant v2.3.14")]
    public void FormatVersion_ShowsThreeParts(int major, int minor, int build, string expected)
        => Assert.Equal(expected, MainWindowViewModel.FormatVersion(new Version(major, minor, build)));

    [Fact]
    public void FormatVersion_WithoutBuildNumber()
        => Assert.Equal("ED Assistant v1.2.0", MainWindowViewModel.FormatVersion(new Version(1, 2)));

    [Fact]
    public void NavigationItem_DesignPage_UsesThePicture()
    {
        using var item = new NavigationItemViewModel("Dashboard", NavigationIcons.Dashboard, new RelayCommand(() => { }),
            typeof(DashboardViewModel));

        Assert.True(item.HasIconPath);
        Assert.Equal(NavigationIcons.Dashboard, item.IconPath);
        Assert.Null(item.TargetInstance);
        Assert.False(item.IsActive);
    }

    [Fact]
    public void NavigationItem_PluginPage_UsesItsMaterialIcon()
    {
        var host = new object();
        using var item = new NavigationItemViewModel("Explorer", MaterialIconKind.Leaf, new RelayCommand(() => { }),
            typeof(object), host);

        Assert.False(item.HasIconPath);
        Assert.Null(item.IconPath);
        Assert.Equal(MaterialIconKind.Leaf, item.MaterialIcon);
        Assert.Same(host, item.TargetInstance);
    }

    [Fact]
    public void NavigationItem_Key_IsTheTitle_UnlessGiven()
    {
        using var page = new NavigationItemViewModel("Ship Locker", NavigationIcons.ShipLocker, new RelayCommand(() => { }),
            typeof(DashboardViewModel), groupKey: NavigationGroups.ShipAndEquipment);
        using var plugin = new NavigationItemViewModel("Explorer", MaterialIconKind.Telescope, new RelayCommand(() => { }),
            typeof(object), new object(), key: "plugin:Explorer", groupKey: NavigationGroups.Exploration);

        Assert.Equal("Ship Locker", page.Key);
        Assert.Equal(NavigationGroups.ShipAndEquipment, page.GroupKey);
        Assert.Equal("plugin:Explorer", plugin.Key);
        Assert.Equal(NavigationGroups.Exploration, plugin.GroupKey);
    }

    [Theory]
    [InlineData(0, false, "0")]
    [InlineData(7, true, "7")]
    [InlineData(99, true, "99")]
    [InlineData(150, true, "99+")]
    public void NavigationItem_Badge_IsCappedAt99(int count, bool shown, string text)
    {
        using var item = new NavigationItemViewModel("Missions", MaterialIconKind.ClipboardListOutline, new RelayCommand(() => { }),
            typeof(object)) { Badge = count };

        Assert.Equal(shown, item.HasBadge);
        Assert.Equal(text, item.BadgeText);
    }

    [Fact]
    public void NavigationItem_MatchesItsPage()
    {
        var host = new object();
        using var page = new NavigationItemViewModel("Dashboard", NavigationIcons.Dashboard, new RelayCommand(() => { }),
            typeof(string));
        using var plugin = new NavigationItemViewModel("Explorer", MaterialIconKind.Telescope, new RelayCommand(() => { }),
            typeof(object), host);

        Assert.True(page.Matches("a page"));
        Assert.False(page.Matches(42));
        Assert.False(page.Matches(null));
        Assert.True(plugin.Matches(host));
        Assert.False(plugin.Matches(new object()));
    }

    [Fact]
    public void AutoWatchColour_FollowsTheDesign()
    {
        var converter = new AutoWatchForegroundConverter();

        Assert.Same(AutoWatchForegroundConverter.Active, converter.Convert(true, typeof(object), null, CultureInfo.InvariantCulture));
        Assert.Same(AutoWatchForegroundConverter.Inactive, converter.Convert(false, typeof(object), null, CultureInfo.InvariantCulture));
        Assert.Same(AutoWatchForegroundConverter.Inactive, converter.Convert(null, typeof(object), null, CultureInfo.InvariantCulture));
        Assert.Equal(Color.Parse("#3DDC97"), AutoWatchForegroundConverter.Active.Color);
        Assert.Equal(Color.Parse("#F0453A"), AutoWatchForegroundConverter.Inactive.Color);
    }
}
