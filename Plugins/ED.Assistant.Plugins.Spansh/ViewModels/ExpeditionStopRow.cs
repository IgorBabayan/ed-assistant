using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

/// <summary>One stop of the route. Texts are built once; only the tick and the "next" mark change.</summary>
public sealed partial class ExpeditionStopRow : ObservableObject
{
    public ExpeditionStopRow(int index, ExpeditionStop stop)
    {
        Stop = stop;
        Number = (index + 1).ToString(CultureInfo.InvariantCulture);
        Jumps = ExpeditionDisplay.Jumps(stop.Jumps);
        Bodies = ExpeditionDisplay.Bodies(stop);
        Value = stop.Value > 0 ? ExpeditionDisplay.Credits(stop.Value) : string.Empty;
    }

    public ExpeditionStop Stop { get; }
    public string System => Stop.System;
    public string Number { get; }
    public string Jumps { get; }
    public string Bodies { get; }
    public bool HasBodies => Bodies.Length > 0;
    public string Value { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    public partial bool IsVisited { get; set; }

    [ObservableProperty]
    public partial bool IsNext { get; set; }

    public string ToggleTip => IsVisited ? "Mark as not visited" : "Mark as visited";
}
