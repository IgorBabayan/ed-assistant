using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

namespace ED.Assistant.Plugins.ExobiologyRoute.Views;

/// <summary>
/// The Exobiology route page. Moving a planet between the groups is animated as on the Expedition page: the row swipes out
/// (left into "Visited", right back into "Not visited"), its gap closes, then the page moves it and
/// it opens a gap in its place in the other group and slides in, if that group is open. A system's mark moves the
/// system with all its planets the same way, as one row. Frames are
/// driven by the render loop (a few property writes per frame), so only the moving row
/// is touched and nothing runs once it has landed.
/// </summary>
public partial class ExobiologyRouteView : UserControl
{
    private static readonly TimeSpan SwipeTime = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan CloseTime = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan OpenTime = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan SlideInTime = TimeSpan.FromMilliseconds(260);

    // How far a landing row slides in from, as a part of the list's width
    private const double SlideInShare = 0.25;

    private bool _moving;
    private BioPlanetRow? _landing;
    private double _landingDirection;

    public ExobiologyRouteView()
    {
        InitializeComponent();
        AddHandler(Button.ClickEvent, OnClick);
        foreach (var name in new[] { "NotVisitedList", "VisitedList" })
            if (this.FindControl<ItemsControl>(name) is { } list)
                list.ContainerPrepared += OnContainerPrepared;
    }

    private async void OnClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button || !button.Classes.Contains("bio-tick"))
            return;

        // A planet's mark moves that planet; a system's moves every planet under it, as one row
        BioPlanetRow row;
        var system = button.DataContext as BioSystemRow;
        if (system is { Planets.Count: > 0 })
            row = system.Planets[0];
        else if (button.DataContext is BioPlanetRow planet)
            row = planet;
        else
            return;
        e.Handled = true;
        if (_moving || DataContext is not ExobiologyRouteViewModel vm)
            return;

        // Swipe left into "Visited", right back into "Not visited"
        var direction = row.IsVisited ? 1d : -1d;
        var list = button.GetVisualAncestors().OfType<ItemsControl>().FirstOrDefault();
        var container = list?.ContainerFromItem(system ?? (object)row);

        _moving = true;
        try
        {
            if (container is not null)
                await SwipeOut(container, direction);

            // The row lands at the head of the other group: its new container (or its system's) slides in when built
            _landing = row;
            _landingDirection = direction;
            if (system is not null)
                vm.ToggleSystemVisitedCommand.Execute(system);
            else
                vm.ToggleVisitedCommand.Execute(row);
            if (container is not null)
                Reset(container);

            // A closed group builds nothing: forget the landing once this layout pass is over
            Dispatcher.UIThread.Post(() => _landing = null, DispatcherPriority.Loaded);
        }
        finally
        {
            _moving = false;
        }
    }

    private void OnContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (_landing is not { } row || sender is not ItemsControl list || !Holds(e.Container, row))
            return;

        _landing = null;
        _ = SlideIn(list, e.Container, _landingDirection);
    }

    /// <summary>Whether <paramref name="container"/> shows <paramref name="row"/>, alone or in its system.</summary>
    private static bool Holds(Control container, BioPlanetRow row)
    {
        var item = container is ContentPresenter { Content: { } content } ? content : container.DataContext;
        return ReferenceEquals(item, row) || item is BioSystemRow system && system.Planets.Contains(row);
    }

    /// <summary>Slides the row out and fades it, then closes its gap.</summary>
    private static async Task SwipeOut(Control container, double direction)
    {
        var width = container.Bounds.Width;
        var height = container.Bounds.Height;
        var shift = new TranslateTransform();
        container.RenderTransform = shift;

        await RowAnimation.Run(container, SwipeTime, t =>
        {
            var k = RowAnimation.EaseInOut(t);
            shift.X = direction * width * k;
            container.Opacity = 1 - k;
        });

        container.ClipToBounds = true;
        await RowAnimation.Run(container, CloseTime, t => container.MaxHeight = height * (1 - RowAnimation.EaseInOut(t)));
    }

    /// <summary>Opens a gap as tall as the row, then slides the row in, carrying on the swipe's direction.</summary>
    private static async Task SlideIn(ItemsControl list, Control container, double direction)
    {
        // The row's height before it is squeezed into the gap; measuring a just-built row is what its panel does next anyway
        var width = list.Bounds.Width;
        container.Measure(new Size(width > 0 ? width : double.PositiveInfinity, double.PositiveInfinity));
        var height = container.DesiredSize.Height;

        var from = -direction * Math.Max(width, 1) * SlideInShare;
        var shift = new TranslateTransform { X = from };
        container.RenderTransform = shift;
        container.Opacity = 0;

        if (height > 0)
        {
            container.ClipToBounds = true;
            await RowAnimation.Run(container, OpenTime, t => container.MaxHeight = height * RowAnimation.EaseInOut(t));
            container.ClearValue(Layoutable.MaxHeightProperty);
            container.ClearValue(Visual.ClipToBoundsProperty);
        }

        await RowAnimation.Run(container, SlideInTime, t =>
        {
            var k = RowAnimation.EaseOut(t);
            shift.X = from * (1 - k);
            container.Opacity = k;
        });

        Reset(container);
    }

    /// <summary>Gives a container back as the panel built it: it is reused for other rows.</summary>
    private static void Reset(Control container)
    {
        container.ClearValue(Visual.RenderTransformProperty);
        container.ClearValue(Visual.OpacityProperty);
        container.ClearValue(Layoutable.MaxHeightProperty);
        container.ClearValue(Visual.ClipToBoundsProperty);
    }
}
