using Avalonia.Input;
using Avalonia.Interactivity;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Presentation.Views.Shell;

// Custom title bar content with native caption buttons and native move / maximize, see MainWindow.axaml
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // Tunnel: Ctrl+K works whatever has the focus, text boxes of the pages included
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!QuickSearchViewModel.IsShortcut(e.Key, e.KeyModifiers) || DataContext is not MainWindowViewModel shell)
            return;

        shell.Sidebar.QuickSearch.Toggle();
        e.Handled = true;
    }
}
