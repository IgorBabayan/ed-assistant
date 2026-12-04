using Material.Icons;
using System.Windows.Input;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>A page in the navigation sidebar.</summary>
public partial class NavigationItemViewModel : BaseViewModel
{
    public string Title { get; }

    /// <summary>Icon picture from the design (avares:// path); null for plugin pages.</summary>
    public string? IconPath { get; }

    /// <summary>Plugin pages bring their own Material icon.</summary>
    public MaterialIconKind MaterialIcon { get; }

    public bool HasIconPath => IconPath is not null;

    public ICommand Command { get; }
    
    public object? TargetInstance { get; }

    /// <summary>The view model this item navigates to; used to compute the active state.</summary>
    public Type TargetViewModel { get; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    public NavigationItemViewModel(string title, string iconPath, ICommand command, Type targetViewModel)
    {
        Title = title;
        IconPath = iconPath;
        Command = command;
        TargetViewModel = targetViewModel;
    }

    public NavigationItemViewModel(string title, MaterialIconKind icon, ICommand command, Type targetViewModel,
        object? targetInstance = null)
    {
        Title = title;
        MaterialIcon = icon;
        Command = command;
        TargetViewModel = targetViewModel;
        TargetInstance = targetInstance;
    }
}

/// <summary>Asset paths of the sidebar icons (taken from the design, see Assets/UI).</summary>
public static class NavigationIcons
{
    private const string Root = "avares://ED.Assistant/Assets/UI/Icons/";

    public const string Dashboard = Root + "nav-dashboard.png";
    public const string System = Root + "nav-system.png";
    public const string Materials = Root + "nav-materials.png";
    public const string ShipLocker = Root + "nav-shiplocker.png";
    public const string Exobiology = Root + "nav-exobiology.png";
    public const string Engineering = Root + "nav-engineering.png";
    public const string Evaluator = Root + "nav-evaluator.png";
    public const string Journal = Root + "button-guide.png";
}
