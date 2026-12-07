using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

/// <summary>A body to visit on a stop: its full name, and its type (or, for Exomastery, the species).</summary>
public sealed record ExpeditionBodyRow(string Name, string Detail)
{
    public static ExpeditionBodyRow From(ExpeditionBody body) =>
        new(body.Name, body.Species.Length > 0 ? body.Species : body.Subtype);
}

/// <summary>One stop of the route. Texts are built once; only the tick and the group-head marks change.</summary>
public sealed partial class ExpeditionStopRow : ObservableObject
{
    public ExpeditionStopRow(int index, ExpeditionStop stop)
    {
        Stop = stop;
        Number = (index + 1).ToString(CultureInfo.InvariantCulture);
        Jumps = ExpeditionDisplay.Jumps(stop.Jumps);
        var bodies = new ExpeditionBodyRow[stop.Bodies.Count];
        for (var i = 0; i < bodies.Length; i++)
            bodies[i] = ExpeditionBodyRow.From(stop.Bodies[i]);
        Bodies = bodies;
        Value = stop.Value > 0 ? ExpeditionDisplay.Credits(stop.Value) : string.Empty;
    }

    public ExpeditionStop Stop { get; }
    public string System => Stop.System;
    public string Number { get; }
    public string Jumps { get; }
    /// <summary>The BODY column: one line per body, as Spansh lists them.</summary>
    public IReadOnlyList<ExpeditionBodyRow> Bodies { get; }
    public string Value { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    public partial bool IsVisited { get; set; }

    /// <summary>The next stop along the route: the first of the "Not visited" group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle), nameof(ToggleTip))]
    public partial bool IsNext { get; set; }

    /// <summary>The stop ticked last: the first of the "Visited" group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle), nameof(ToggleTip))]
    public partial bool IsLastVisited { get; set; }

    /// <summary>Only the head of each group moves: the next stop forward, the last visited one back.</summary>
    public bool CanToggle => IsNext || IsLastVisited;

    public string ToggleTip => (IsVisited, CanToggle) switch
    {
        (true, true) => "Mark as not visited",
        (false, true) => "Mark as visited",
        (true, false) => "Only the last visited system can be marked as not visited",
        _ => "Only the next stop can be marked as visited"
    };
}
