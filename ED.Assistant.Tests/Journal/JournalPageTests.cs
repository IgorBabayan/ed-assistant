using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Journal;
using ED.Assistant.Presentation.ViewModels.Journal;
using ED.Assistant.Tests.Inventory;
using Material.Icons;

namespace ED.Assistant.Tests.Journal;

/// <summary>The redesigned Journal page: summaries, groups, filters, order and the selected line.</summary>
public sealed class JournalPageTests
{
    private static long _sequence;

    private static JournalEntryViewModel Line(string json) => new(new JournalLogEntry(++_sequence, json));

    private static JournalEntryViewModel Music(string time, string track = "OnFoot") =>
        Line($$"""{"timestamp":"2026-12-01T12:{{time}}Z","event":"Music","MusicTrack":"{{track}}"}""");

    private static JournalEntryViewModel Organic(string time) =>
        Line($$"""{"timestamp":"2026-12-01T12:{{time}}Z","event":"ScanOrganic","ScanType":"Sample","Genus":"$Codex_Ent_Bacterial_Genus_Name;","Genus_Localised":"Bacterium","Species_Localised":"Bacterium Aurasus","Body":41,"StarSystem":"Byeia Aod ZB-F c11-8"}""");

    private static JournalEntryViewModel Disembark(string time) =>
        Line($$"""{"timestamp":"2026-12-01T12:{{time}}Z","event":"Disembark","SRV":true,"Taxi":false,"Multicrew":false,"OnPlanet":true}""");

    private static JournalEntryViewModel Shutdown(string time) =>
        Line($$"""{"timestamp":"2026-12-01T12:{{time}}Z","event":"Shutdown"}""");

    private static JournalViewModel CreateViewModel() => new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

    [Fact]
    public void Line_IsReadOnce_WithItsSummaryGroupAndTime()
    {
        var line = Organic("30:23");

        Assert.Equal("ScanOrganic", line.EventName);
        Assert.Equal("Organic scan: Bacterium Aurasus (sample)", line.Summary);
        Assert.Equal(JournalCategories.Organic, line.Category);
        Assert.Equal(MaterialIconKind.Leaf, line.Icon);
        Assert.Equal("2026-12-01T12:30:23Z", line.TimestampText);
        Assert.Equal(new DateTime(2026, 12, 1, 12, 30, 23, DateTimeKind.Utc), line.Timestamp);
    }

    [Fact]
    public void Line_Metadata_IsTheTopLevelValues()
    {
        var metadata = Organic("30:23").Metadata;

        Assert.Equal(new[] { "ScanType", "Genus", "Genus_Localised", "Species_Localised", "Body", "StarSystem" }, metadata.Select(f => f.Key));
        Assert.Equal("41", metadata.Single(f => f.Key == "Body").Value);
        Assert.Contains("\"ScanType\": \"Sample\"", Organic("30:23").FormattedJson);
    }

    [Theory]
    [InlineData("""{"event":"Music","MusicTrack":"OnFoot"}""", "Music track: OnFoot")]
    [InlineData("""{"event":"Embark","SRV":true,"Taxi":false,"Multicrew":false}""", "Embarked (SRV: Yes, Taxi: No, Multicrew: No)")]
    [InlineData("""{"event":"Liftoff","PlayerControlled":true}""", "Liftoff (Player-controlled)")]
    [InlineData("""{"event":"FSDJump","StarSystem":"Sol","JumpDist":7.5}""", "Jumped to Sol (7.5 ly)")]
    [InlineData("""{"event":"Shutdown"}""", "Game shutdown")]
    [InlineData("""{"event":"Scan","BodyName":"Sol 3","PlanetClass":"Earthlike body","WasDiscovered":false}""", "Scan: Sol 3 (Earthlike body), first discovery")]
    [InlineData("""{"event":"Loadout","Ship":"Explorer_NX","ShipName":"Enterprise","ShipIdent":"SR-2"}""", "Loadout: Explorer_NX \"Enterprise\" (SR-2)")]
    [InlineData("""{"event":"SomethingNew","Alpha":"a","BetaID":4,"Gamma":2,"Delta":true,"Epsilon":"e"}""", "Alpha: a · Gamma: 2 · Delta: Yes")]
    public void Summaries(string json, string summary) => Assert.Equal(summary, Line(json).Summary);

    [Fact]
    public void BrokenLine_IsShownAsIs()
    {
        var line = Line("""{"event":"Mus""");

        Assert.Equal("Unknown", line.EventName);
        Assert.Equal(JournalCategories.Other, line.Category);
        Assert.Null(line.Timestamp);
        Assert.Empty(line.Metadata);
    }

    [Fact]
    public void Page_NewestFirst_WithStatsAndGroupCounts()
    {
        using var vm = CreateViewModel();

        vm.Apply([Music("30:12"), Organic("30:23"), Disembark("30:53"), Shutdown("32:55")], isReset: true);

        Assert.Equal(new[] { "Shutdown", "Disembark", "ScanOrganic", "Music" }, vm.Entries.Select(e => e.EventName));
        Assert.Equal(4, vm.TotalLines);
        Assert.Equal(4, vm.EventTypeCount);
        Assert.Equal("Shutdown", vm.LatestEvent);
        Assert.Equal(new[] { "All events", "Disembark", "Music", "ScanOrganic", "Shutdown" }, vm.EventTypes);
        Assert.Equal(4, Chip(vm, JournalCategories.All));
        Assert.Equal(1, Chip(vm, JournalCategories.Organic));
        Assert.Equal(1, Chip(vm, JournalCategories.OnFoot));
        Assert.Equal(2, Chip(vm, JournalCategories.Other));
    }

    private static int Chip(JournalViewModel vm, string key) => vm.Categories.Single(c => c.Key == key).Count;

    [Fact]
    public void Page_NewLines_GoOnTop()
    {
        using var vm = CreateViewModel();
        vm.Apply([Music("30:12")], isReset: true);

        vm.Apply([Organic("30:23")], isReset: false);

        Assert.Equal(new[] { "ScanOrganic", "Music" }, vm.Entries.Select(e => e.EventName));
        Assert.Equal(1, Chip(vm, JournalCategories.Organic));

        vm.SelectedSort = JournalFilter.OldestFirst;
        vm.Apply([Shutdown("32:55")], isReset: false);

        Assert.Equal(new[] { "Music", "ScanOrganic", "Shutdown" }, vm.Entries.Select(e => e.EventName));
    }

    [Fact]
    public void Page_Capacity_DropsTheOldestLines()
    {
        using var vm = CreateViewModel();
        vm.Apply([Music("30:12"), Organic("30:23")], isReset: true, capacity: 2);

        vm.Apply([Shutdown("32:55")], isReset: false, capacity: 2);

        Assert.Equal(new[] { "Shutdown", "ScanOrganic" }, vm.Entries.Select(e => e.EventName));
        Assert.Equal(2, vm.EventTypeCount);
        Assert.DoesNotContain("Music", vm.EventTypes);
    }

    [Fact]
    public void Page_Filters()
    {
        using var vm = CreateViewModel();
        vm.Apply([Music("30:12"), Organic("30:23"), Disembark("30:53"), Shutdown("32:55")], isReset: true);

        vm.SelectCategoryCommand.Execute(JournalCategories.Organic);
        Assert.Equal(new[] { "ScanOrganic" }, vm.Entries.Select(e => e.EventName));
        Assert.True(vm.Categories.Single(c => c.Key == JournalCategories.Organic).IsSelected);

        vm.SelectCategoryCommand.Execute(JournalCategories.All);
        vm.SelectedEventType = "Music";
        Assert.Equal(new[] { "Music" }, vm.Entries.Select(e => e.EventName));
        Assert.Equal(1, Chip(vm, JournalCategories.All)); // chips count what the other filters leave

        vm.SelectedEventType = JournalFilter.AllEvents;
        vm.SelectedTimeRange = JournalFilter.Last15Minutes; // counted back from the newest line, 12:32:55
        Assert.Equal(4, vm.Entries.Count);
    }

    [Fact]
    public void Filter_SearchesTheLineAndTheSummary_AndTheTimeRange()
    {
        var newest = new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc);

        Assert.True(new JournalFilter("aurasus sample", null, null, null, null).IsMatch(Organic("30:23")));
        Assert.True(new JournalFilter("track:", null, null, null, null).IsMatch(Music("30:12"))); // "track:" is only in the summary
        Assert.False(new JournalFilter("aurasus earthlike", null, null, null, null).IsMatch(Organic("30:23")));
        Assert.False(new JournalFilter(null, null, null, JournalFilter.Last15Minutes, newest).IsMatch(Organic("30:23")));
        Assert.True(new JournalFilter(null, null, null, JournalFilter.LastHour, newest).IsMatch(Organic("30:23")));
        Assert.True(JournalFilter.Empty.IsEmpty);
    }

    [Fact]
    public void Page_PreviousAndNext_WalkTheShownLines()
    {
        using var vm = CreateViewModel();
        vm.Apply([Music("30:12"), Organic("30:23"), Shutdown("32:55")], isReset: true);

        vm.SelectNextCommand.Execute(null);
        Assert.Equal("Shutdown", vm.SelectedEntry?.EventName);
        Assert.Equal("#1 of 3", vm.SelectedPosition);

        vm.SelectNextCommand.Execute(null);
        vm.SelectNextCommand.Execute(null);
        vm.SelectNextCommand.Execute(null);
        Assert.Equal("Music", vm.SelectedEntry?.EventName);
        Assert.Equal("#3 of 3", vm.SelectedPosition);

        vm.SelectPreviousCommand.Execute(null);
        Assert.Equal("ScanOrganic", vm.SelectedEntry?.EventName);
    }

    [Fact]
    public void Page_Export_IsTheShownLinesInFileOrder()
    {
        using var vm = CreateViewModel();
        var music = Music("30:12");
        var shutdown = Shutdown("32:55");
        vm.Apply([music, Organic("30:23"), shutdown], isReset: true);
        vm.SelectCategoryCommand.Execute(JournalCategories.Other);

        Assert.Equal(music.RawLine + Environment.NewLine + shutdown.RawLine, vm.ExportText());
    }

    [Fact]
    public void Page_Empty()
    {
        using var vm = CreateViewModel();

        vm.Apply([], isReset: true);

        Assert.False(vm.HasEntries);
        Assert.Equal("—", vm.LatestEvent);
        Assert.StartsWith("No journal lines loaded yet", vm.EmptyMessage);
    }
}
