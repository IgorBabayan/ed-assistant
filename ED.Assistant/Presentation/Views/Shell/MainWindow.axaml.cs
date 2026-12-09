using Avalonia.Input;
using Avalonia.Interactivity;
using ED.Assistant.Application.Instance;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Presentation.Views.Shell;

// Custom title bar content with native caption buttons and native move / maximize, see MainWindow.axaml
public partial class MainWindow : Window
{
    // What a minimized window goes back to when another start of the app brings it up
    private WindowState _lastShownState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();

        // Tunnel: Ctrl+K works whatever has the focus, text boxes of the pages included
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>Shows the window, restores it if minimized and gives it the focus.</summary>
    public void BringToFront()
    {
        if (!IsVisible)
            Show();

        WindowState = WindowActivation.RestoredState(WindowState, _lastShownState);
        Activate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() is var state
                                                   && state != WindowState.Minimized)
            _lastShownState = state;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!QuickSearchViewModel.IsShortcut(e.Key, e.KeyModifiers) || DataContext is not MainWindowViewModel shell)
            return;

        shell.Sidebar.QuickSearch.Toggle();
        e.Handled = true;
    }
}
