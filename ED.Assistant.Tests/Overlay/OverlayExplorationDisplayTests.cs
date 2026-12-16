using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Types;
using ED.Assistant.Presentation.Helpers.Bodies;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The overlay's body list: biology per planet, mapping with the Explorer plugin, crown and highlight.</summary>
public sealed class OverlayExplorationDisplayTests
{
    private const string Bio = "$SAA_SignalType_Biological;";
    private const string System = "Schee Flyuae GC-I c24-443";
    private const long Address = 42;

    private static JournalState State()
    {
        var state = new JournalState { FSDJump = new FSDJumpEvent { StarSystem = System, SystemAddress = Address } };
        return state;
    }

    private static void Planet(JournalState state, int body, string name, string planetClass, string terraform = "", double mass = 1)
    {
        state.Scans[body] = new ScanEvent
        {
            BodyId = body, BodyName = $"{System} {name}", SystemAddress = Address,
            PlanetClass = planetClass, TerraformState = terraform, MassEM = mass
        };
    }

    private static void Signals(JournalState state, int body, string name, int fss = 0, int saa = 0)
    {
        if (fss > 0)
            state.FSSSignals[body] = new FSSBodySignalsEvent
                { BodyId = body, BodyName = $"{System} {name}", SystemAddress = Address, Signals = [new SignalItem { TypeId = Bio, Count = fss }] };
        if (saa > 0)
            state.SAASignals[body] = new SAASignalsFoundEvent
                { BodyId = body, BodyName = $"{System} {name}", SystemAddress = Address, Signals = [new SignalItem { TypeId = Bio, Count = saa }] };
    }

    private static void Organic(JournalState state, int body, string species, string scanType) =>
        state.Organics.Add(new ScanOrganicEvent { BodyId = body, SystemAddress = Address, SpeciesId = species, ScanType = scanType });

    private static OverlayExplorationDisplay Build(JournalState state, bool explorer = false, OverlayFocus focus = default) =>
        OverlayExplorationDisplay.From(state, explorer, focus);

    [Fact]
    public void BeforeTheGame_IsEmpty()
    {
        Assert.Same(OverlayExplorationDisplay.Empty, Build(new JournalState()));
        Assert.False(OverlayExplorationDisplay.Empty.HasRows);
    }

    [Fact]
    public void Biology_OnlyTheSamplesStillToDoHaveDots_PerBody()
    {
        var state = State();
        Planet(state, 3, "C 1", "Earthlike body");
        Signals(state, 3, "C 1", fss: 4);
        Organic(state, 3, "$Species_A;", (string)ScanType.Log);
        Organic(state, 3, "$Species_A;", (string)ScanType.Sample);
        Organic(state, 3, "$Species_A;", (string)ScanType.Analyse);   // collected
        Organic(state, 3, "$Species_B;", (string)ScanType.Analyse);   // collected
        Organic(state, 3, "$Species_C;", (string)ScanType.Log);       // in progress

        var row = Assert.Single(Build(state).Rows);

        Assert.Equal((4, 2, 1), (row.BioTotal, row.BioCollected, row.BioInProgress));
        Assert.Equal("2 / 4", row.BioText);
        Assert.False(row.IsBioComplete);
        // Collected species get no dot: one in progress, one still to find
        Assert.Equal(new[] { true, false }, row.Dots.Select(d => d.IsInProgress));
        Assert.True(row.Dots[1].IsRemaining);
    }

    [Fact]
    public void Biology_TheSurfaceScanCountWins_AndSampledSpeciesAlwaysCount()
    {
        var state = State();
        Signals(state, 1, "A 1", fss: 2, saa: 3);
        // Sampled without the signals being known: still a signal
        Organic(state, 2, "$Species_A;", (string)ScanType.Analyse);

        var display = Build(state);

        Assert.Equal(4, display.BioSignalCount);
        Assert.Equal(3, display.Rows.Single(r => r.BodyId == 1).BioTotal);
        // Body 2 has all its species: it leaves the list, its signal still counts
        Assert.DoesNotContain(display.Rows, r => r.BodyId == 2);
    }

    [Fact]
    public void FullyCollectedBodies_Leave_UnlessTheExplorerPluginStillHasThemToMap()
    {
        var state = State();
        Planet(state, 1, "C 2", "High metal content body", "Terraformable");
        Planet(state, 2, "C 4", "Rocky body");
        Signals(state, 1, "C 2", saa: 1);
        Signals(state, 2, "C 4", saa: 1);
        Organic(state, 1, "$Species_A;", (string)ScanType.Analyse);
        Organic(state, 2, "$Species_A;", (string)ScanType.Analyse);
        state.MappedBodies.Add(2);

        Assert.False(Build(state).HasRows);

        // Explorer: C 2 is still to map, so it stays (all collected, no dots); C 4 is done
        var row = Assert.Single(Build(state, explorer: true).Rows);
        Assert.Equal(("C 2", true, OverlayMapping.NotMapped), (row.Name, row.IsBioComplete, row.Mapping));
        Assert.Empty(row.Dots);
        Assert.Equal(2, Build(state, explorer: true).BioSignalCount);
    }

    [Fact]
    public void WithoutTheExplorerPlugin_OnlyBodiesWithBiology_AndNoMapping()
    {
        var state = State();
        Planet(state, 1, "B 1", "Sudarsky class I gas giant");
        Planet(state, 2, "C 5", "Icy body");
        Signals(state, 2, "C 5", fss: 1);
        state.MappedBodies.Add(1);

        var display = Build(state);

        var row = Assert.Single(display.Rows);
        Assert.Equal("C 5", row.Name);
        Assert.Equal(OverlayMapping.Hidden, row.Mapping);
        Assert.False(row.ShowsMapping);
        Assert.False(display.ShowsMapping);
        Assert.Equal(2, display.PlanetCount);
    }

    [Fact]
    public void WithTheExplorerPlugin_APlanetOnlyToMap_LeavesOnceMapped()
    {
        var state = State();
        Planet(state, 1, "B 1", "Earthlike body");
        Planet(state, 2, "C 3", "High metal content body", "Terraformable");

        Assert.Equal("B 1", Assert.Single(Build(state, explorer: true).Rows, r => r.IsBest).Name);

        state.MappedBodies.Add(1);
        var display = Build(state, explorer: true);

        // The crown moves to the most valuable of those left; the planet still counts in the header
        var row = Assert.Single(display.Rows);
        Assert.Equal(("C 3", true, OverlayMapping.NotMapped), (row.Name, row.IsBest, row.Mapping));
        Assert.Equal(2, display.PlanetCount);

        state.MappedBodies.Add(2);
        Assert.False(Build(state, explorer: true).HasRows);
    }

    [Fact]
    public void WithTheExplorerPlugin_AMappedPlanetWithBiologyLeft_StaysUntilCollected()
    {
        var state = State();
        Planet(state, 1, "C 2", "High metal content body", "Terraformable");
        state.MappedBodies.Add(1);
        Assert.False(Build(state, explorer: true).HasRows);

        // The surface scan found biology: something to collect, so it is listed
        Signals(state, 1, "C 2", saa: 1);
        var row = Assert.Single(Build(state, explorer: true).Rows);
        Assert.Equal((OverlayMapping.Mapped, "0 / 1"), (row.Mapping, row.BioText));

        Organic(state, 1, "$Species_A;", (string)ScanType.Analyse);
        Assert.False(Build(state, explorer: true).HasRows);
    }

    [Fact]
    public void WithTheExplorerPlugin_ValuablePlanets_MappedMappingAndNotMapped()
    {
        var state = State();
        Planet(state, 1, "B 1", "Water world");
        Signals(state, 1, "B 1", saa: 1);   // mapped, its biology still to collect
        Planet(state, 2, "C 3", "High metal content body", "Terraformable");
        Planet(state, 3, "C 1", "Ammonia world");
        Planet(state, 4, "C 4", "Rocky body");   // not valuable, no biology: no row
        state.Scans[5] = new ScanEvent { BodyId = 5, BodyName = $"{System} A", SystemAddress = Address, StarType = "K" };   // a star: no row
        state.MappedBodies.Add(1);

        var display = Build(state, explorer: true, new OverlayFocus($"{System} C 3", $"{System} C 3"));

        Assert.True(display.ShowsMapping);
        Assert.Equal(4, display.PlanetCount);
        Assert.Equal(new[] { "B 1", "C 1", "C 3" }, display.Rows.Select(r => r.Name).Order());
        Assert.Equal(OverlayMapping.Mapped, display.Rows.Single(r => r.Name == "B 1").Mapping);
        var mapping = display.Rows.Single(r => r.Name == "C 3");
        Assert.Equal((OverlayMapping.Mapping, "Mapping", true), (mapping.Mapping, mapping.MappingText, mapping.IsCurrent));
        var ammonia = display.Rows.Single(r => r.Name == "C 1");
        Assert.Equal((OverlayMapping.NotMapped, "Not mapped", "–"), (ammonia.Mapping, ammonia.MappingText, ammonia.BioText));
        Assert.False(ammonia.HasBio);
    }

    [Fact]
    public void ValuablePlanets_ShowTheirMappedValue_OtherPlanetsNone()
    {
        var state = State();
        Planet(state, 1, "C 1", "Earthlike body");
        Planet(state, 2, "C 2", "Rocky body");
        Signals(state, 2, "C 2", fss: 1);

        var display = Build(state, explorer: true);

        var earthlike = display.Rows.Single(r => r.Name == "C 1");
        var expected = BodyValues.Estimate(state.Scans[1])!.Value.BestValue;
        Assert.True(earthlike.HasValue);
        Assert.Equal(OverlayExplorationDisplay.ValueText(expected), earthlike.ValueText);
        Assert.EndsWith(" M Cr", earthlike.ValueText);
        // Listed for its biology, not valuable: no value
        Assert.False(display.Rows.Single(r => r.Name == "C 2").HasValue);
    }

    [Theory]
    [InlineData(1_254_000, "1.25 M Cr")]
    [InlineData(850_000, "0.85 M Cr")]
    [InlineData(2_500_000_000, "2.5 B Cr")]
    public void ValueText_IsCompact(long credits, string expected) =>
        Assert.Equal(expected, OverlayExplorationDisplay.ValueText(credits));

    [Fact]
    public void WithTheExplorerPlugin_APlanetThatIsNotValuable_ShowsOnlyForItsBiology()
    {
        var state = State();
        Planet(state, 1, "1", "High metal content body");   // not terraformable, small: not valuable
        Planet(state, 2, "6", "High metal content body");
        Signals(state, 2, "6", saa: 1);
        Planet(state, 3, "7", "High metal content body");   // all collected, not valuable: done
        Signals(state, 3, "7", saa: 1);
        Organic(state, 3, "$Species_A;", (string)ScanType.Analyse);

        var row = Assert.Single(Build(state, explorer: true).Rows);

        Assert.Equal(("6", OverlayMapping.NotMapped, "0 / 1"), (row.Name, row.Mapping, row.BioText));
    }

    [Fact]
    public void InTheSystemsOrder_AsOnTheSystemPage_WithTheCrownOnTheMostValuable()
    {
        // Eol Prou FL-M c8-219: the AB barycentre (1) with AB 3, AB 4, AB 5 around it; star C (2) with C 5, C 7.
        // Scanned in another order, AB 5 is the water world, C 5 has a moon C 5 a.
        var state = State();
        Orbiting(state, 20, "C 7", "High metal content body", "", 2, 0);
        Signals(state, 20, "C 7", fss: 1);
        Orbiting(state, 12, "AB 4", "High metal content body", "Terraformable", 1, 0);
        Orbiting(state, 18, "C 5", "High metal content body", "Terraformable", 2, 0);
        Orbiting(state, 19, "C 5 a", "Earthlike body", "", 18, 2, 0);
        Orbiting(state, 14, "AB 5", "Water world", "", 1, 0);
        Orbiting(state, 10, "AB 3", "High metal content body", "Terraformable", 1, 0);

        var rows = Build(state, explorer: true).Rows;

        Assert.Equal(new[] { "AB 3", "AB 4", "AB 5", "C 5", "C 5 a", "C 7" }, rows.Select(r => r.Name));
        // The crown stays on the most valuable body wherever it sits: the Earth-like moon
        Assert.Equal("C 5 a", Assert.Single(rows, r => r.IsBest).Name);
    }

    [Fact]
    public void OrbitPath_FromTheTopOfTheSystemDown()
    {
        var scan = new ScanEvent
        {
            BodyId = 19,
            Parents = [new Parent { Type = "Planet", BodyId = 18 }, new Parent { Type = "Star", BodyId = 2 }, new Parent { Type = "Null", BodyId = 0 }]
        };

        Assert.Equal(new[] { 0, 2, 18, 19 }, OverlayExplorationDisplay.OrbitPath(19, scan));
        Assert.Equal(new[] { 7 }, OverlayExplorationDisplay.OrbitPath(7, null));
        // A body before its moons; siblings by id
        Assert.True(OverlayExplorationDisplay.CompareOrbits([0, 2, 18], [0, 2, 18, 19]) < 0);
        Assert.True(OverlayExplorationDisplay.CompareOrbits([0, 1, 14], [0, 2, 18]) < 0);
        Assert.Equal(0, OverlayExplorationDisplay.CompareOrbits([0, 1], [0, 1]));
    }

    /// <summary>A planet orbiting <paramref name="parents"/>, nearest first (as in the Scan event).</summary>
    private static void Orbiting(JournalState state, int body, string name, string planetClass, string terraform, params int[] parents)
    {
        Planet(state, body, name, planetClass, terraform);
        state.Scans[body].Parents = parents.Select(id => new Parent { Type = id == 0 ? "Null" : "Star", BodyId = id }).ToList();
    }

    [Fact]
    public void Rows_KindAndPicture()
    {
        var state = State();
        Planet(state, 1, "C 2", "High metal content body", "Terraformable");
        Signals(state, 1, "C 2", fss: 1);
        Signals(state, 2, "C 7", fss: 2);   // not scanned yet

        var display = Build(state);

        var scanned = display.Rows.Single(r => r.BodyId == 1);
        Assert.Equal(("C 2", "High Metal Content (TF)", BodyKinds.HighMetal), (scanned.Name, scanned.Kind, scanned.PlanetKind));
        var unscanned = display.Rows.Single(r => r.BodyId == 2);
        Assert.Equal(("C 7", false, BodyKinds.Unknown), (unscanned.Name, unscanned.HasKind, unscanned.PlanetKind));
    }

    [Fact]
    public void OtherSystems_AreIgnored()
    {
        var state = State();
        state.FSSSignals[1] = new FSSBodySignalsEvent
            { BodyId = 1, BodyName = "Elsewhere 1", SystemAddress = 7, Signals = [new SignalItem { TypeId = Bio, Count = 3 }] };
        state.Organics.Add(new ScanOrganicEvent { BodyId = 1, SystemAddress = 7, SpeciesId = "$x;", ScanType = (string)ScanType.Analyse });

        var display = Build(state);

        Assert.False(display.HasRows);
        Assert.Equal(0, display.BioSignalCount);
    }

    [Fact]
    public void ManySignals_DotsAreCapped()
    {
        var state = State();
        Signals(state, 1, "A 1", fss: 12);

        var row = Assert.Single(Build(state).Rows);

        Assert.Equal(OverlayBodyRow.MaxDots, row.Dots.Count);
        Assert.Equal("0 / 12", row.BioText);
    }

    [Fact]
    public void EqualContent_IsEqual_SoNothingIsPostedAgain()
    {
        var state = State();
        Planet(state, 1, "C 2", "Icy body");
        Signals(state, 1, "C 2", fss: 2);

        Assert.Equal(Build(state, true), Build(state, true));
        Assert.NotEqual(Build(state, true), Build(state, false));
        Assert.NotEqual(Build(state, true), Build(state, true, new OverlayFocus($"{System} C 2", null)));
    }

    [Theory]
    [InlineData("Schee Flyuae GC-I c24-443 C 2", "C 2")]
    [InlineData("Schee Flyuae GC-I c24-443", "Schee Flyuae GC-I c24-443")]
    [InlineData("Hutton Orbital", "Hutton Orbital")]
    public void ShortName_DropsTheSystem(string body, string expected) =>
        Assert.Equal(expected, OverlayExplorationDisplay.ShortName(body, System));

    [Theory]
    [InlineData("Earthlike body", "", "Earth-like World")]
    [InlineData("High metal content body", "Terraformable", "High Metal Content (TF)")]
    [InlineData("Sudarsky class II gas giant", "", "Class II Gas Giant")]
    [InlineData("Icy body", "Terraformed", "Icy Body")]
    [InlineData("", "", "")]
    public void KindName_IsReadable(string planetClass, string terraform, string expected) =>
        Assert.Equal(expected, OverlayExplorationDisplay.KindName(planetClass, terraform));
}
