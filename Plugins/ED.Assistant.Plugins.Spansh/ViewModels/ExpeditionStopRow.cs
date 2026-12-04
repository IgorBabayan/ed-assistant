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

/// <summary>One stop of the route. Texts are built once; only the tick and the "next" mark change.</summary>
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

    [ObservableProperty]
    public partial bool IsNext { get; set; }

    public string ToggleTip => IsVisited ? "Mark as not visited" : "Mark as visited";
}
