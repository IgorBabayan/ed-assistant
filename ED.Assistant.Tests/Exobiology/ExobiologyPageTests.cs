using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using ED.Assistant.Presentation.Helpers.Bodies;
using ED.Assistant.Presentation.Helpers.Exobiology;
using ED.Assistant.Presentation.ViewModels.Exobiology;
using ED.Assistant.Presentation.ViewModels.System;
using ED.Assistant.Tests.Inventory;
using ED.Assistant.Tests.Presentation;
using Genus = ED.Assistant.Data.Biology.Genus;

namespace ED.Assistant.Tests.Exobiology;

/// <summary>The redesigned Exobiology page: planet cards, Collected / Not Collected, filters.</summary>
public sealed class ExobiologyPageTests
{
    // Body 2: Bacterium Aurasus complete, Stratum Tectonicas at 2 of 3 samples
    // Body 3: Bacterium Cerbrus predicted, Osseus excluded by DSS
    private static IReadOnlyList<OrganicPlanetViewModel> Planets()
    {
        var two = new OrganicPlanetViewModel
        {
            BodyId = 2, Name = "Byeia 2", PlanetKind = BodyKinds.HighMetal, SignalCount = 2, CompletedCount = 1, ValueText = "1 M - 95 M"
        };
        two.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "aurasus", Name = "Bacterium Aurasus", BiologyType = "Bacterium", CollectedCount = 3, Value = 1_000_000
        });
        two.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "tectonicas", Name = "Stratum Tectonicas", BiologyType = "Stratum", CollectedCount = 2, Value = 19_010_000
        });

        var three = new OrganicPlanetViewModel
        {
            BodyId = 3, Name = "Byeia 3", PlanetKind = BodyKinds.Icy, SignalCount = 2, ValueText = "1.69 M - 8.45 M"
        };
        three.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "cerbrus", Name = "Bacterium Cerbrus", BiologyType = "Bacterium", IsPrediction = true, Type = "Predicted", Value = 1_689_800
        });
        three.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "osseus", Name = "Osseus Discus", BiologyType = "Osseus", IsPrediction = true, IsExcluded = true,
            Type = "Excluded by DSS", Value = 12_934_900
        });

        return [two, three];
    }

    private static string[] Names(IEnumerable<OrganicSignalViewModel> rows) => [.. rows.Select(r => r.DisplayName)];

    [Fact]
    public void Status_OfEachRow()
    {
        var planets = Planets();
        var rows = planets.SelectMany(p => p.Signals).ToArray();

        Assert.Equal(new[] { "Collected", "In progress 2/3", "Predicted", "Excluded by DSS" }, rows.Select(r => r.StatusText));
        Assert.Equal(new[] { "complete", "progress", "predicted", "excluded" }, rows.Select(r => r.StatusKind));
        Assert.Equal(new[] { true, true, false, false }, rows.Select(r => r.IsCollected));
        Assert.Equal("2 / 3", rows[1].SamplesText);
    }

    [Fact]
    public void GenusOnlyRow_IsNamedAfterTheGenus()
    {
        var row = new OrganicSignalViewModel { Type = "Fungoida", Name = "—" };

        Assert.Equal("Fungoida (species unknown)", row.DisplayName);
        Assert.Equal("Genus detected", row.StatusText);
        Assert.False(row.IsCollected);
    }

    [Fact]
    public void ImageIsOnlyLoadedWhenTheRowIsOpen()
    {
        var row = new OrganicSignalViewModel { BiologyId = 1201 };
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Null(row.ImageId);

        row.IsExpanded = true;

        Assert.Equal(1201, row.ImageId);
        Assert.Contains(nameof(OrganicSignalViewModel.ImageId), changed);
    }

    [Fact]
    public void Species_GreenFirst_ThenYellow_ThenTheRest_EachMostValuableFirst()
    {
        OrganicSignalViewModel Predicted(string name, decimal value, bool excluded = false) =>
            new() { SpeciesId = name, Name = name, IsPrediction = true, IsExcluded = excluded, Type = "Predicted", Value = value };
        OrganicSignalViewModel Sampled(string name, decimal value) =>
            new() { SpeciesId = name, Name = name, CollectedCount = 1, Value = value };

        var ordered = ExobiologyDisplayBuilder.Order(
        [
            Predicted("Other low", 1_000_000),
            Predicted("Excluded high", 19_010_000, excluded: true),
            Predicted("Medium low", 5_000_000),
            Sampled("Sampled other", 2_000_000),
            Predicted("High low", 10_000_001),
            Predicted("Other high", 4_999_999),
            Sampled("Sampled high", 12_000_000),
            Predicted("Medium high", 10_000_000),
            Predicted("High high", 19_010_000),
            Sampled("Sampled medium", 7_000_000)
        ]);

        // Sampled first, excluded last; within each: green, yellow, the rest, most valuable first
        Assert.Equal(new[]
        {
            "Sampled high", "Sampled medium", "Sampled other",
            "High high", "High low", "Medium high", "Medium low", "Other high", "Other low",
            "Excluded high"
        }, ordered.Select(s => s.Name));
    }

    [Theory]
    [InlineData(4_999_999, false, 2)]
    [InlineData(5_000_000, false, 1)]
    [InlineData(10_000_000, false, 1)]
    [InlineData(10_000_001, false, 0)]
    [InlineData(19_010_000, true, 2)]
    public void ValueRank_FollowsTheValueColour(long value, bool excluded, int rank)
    {
        Assert.Equal(rank, new OrganicSignalViewModel { Value = value, IsExcluded = excluded }.ValueRank);
    }

    [Fact]
    public void Filter_KeepsTheValueOrderInBothGroups()
    {
        var planet = new OrganicPlanetViewModel { BodyId = 7, Name = "Tir 7", SignalCount = 4 };
        foreach (var signal in ExobiologyDisplayBuilder.Order(
                 [
                     new OrganicSignalViewModel { SpeciesId = "a", Name = "A", CollectedCount = 1, Value = 1_000_000 },
                     new OrganicSignalViewModel { SpeciesId = "b", Name = "B", CollectedCount = 2, Value = 15_000_000 },
                     new OrganicSignalViewModel { SpeciesId = "c", Name = "C", IsPrediction = true, Type = "Predicted", Value = 6_000_000 },
                     new OrganicSignalViewModel { SpeciesId = "d", Name = "D", IsPrediction = true, Type = "Predicted", Value = 11_000_000 }
                 ]))
            planet.Signals.Add(signal);

        var card = Assert.Single(ExobiologyFilter.Apply([planet], null, null, null, null, false));

        Assert.Equal(new[] { "B", "A" }, card.Collected.Select(s => s.Name));
        Assert.Equal(new[] { "D", "C" }, card.NotCollected.Select(s => s.Name));
    }

    [Fact]
    public void Filter_SplitsCollectedAndNotCollected()
    {
        var cards = ExobiologyFilter.Apply(Planets(), null, ExobiologyFilter.All, ExobiologyFilter.All, ExobiologyFilter.SortPlanet, hideExcluded: false);

        Assert.Equal(new[] { "Byeia 2", "Byeia 3" }, cards.Select(c => c.Name));
        Assert.Equal(new[] { "Bacterium Aurasus", "Stratum Tectonicas" }, Names(cards[0].Collected));
        Assert.Empty(cards[0].NotCollected);
        Assert.Empty(cards[1].Collected);
        Assert.Equal(new[] { "Bacterium Cerbrus", "Osseus Discus" }, Names(cards[1].NotCollected));
        Assert.Equal("Range: 1 M - 95 M", cards[0].ValueText);
        Assert.Equal("1 / 2", cards[0].SamplesText);
        Assert.Equal(1, cards[1].SpeciesCount); // the excluded prediction doesn't count
    }

    [Fact]
    public void Filter_HidesExcludedSpecies()
    {
        var cards = ExobiologyFilter.Apply(Planets(), null, null, null, null, hideExcluded: true);

        Assert.Equal(new[] { "Bacterium Cerbrus" }, Names(cards[1].NotCollected));
    }

    // Planets() plus a "Predicted (partial)" species on body 3, and one on body 4 that has nothing else
    private static IReadOnlyList<OrganicPlanetViewModel> PlanetsWithPartialPredictions()
    {
        var planets = Planets().ToList();
        planets[1].Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "campestris", Name = "Fonticulua Campestris", BiologyType = "Fonticulua", IsPrediction = true,
            Type = OrganicSignalViewModel.PartialPredictionType, Value = 1_000_000
        });

        var four = new OrganicPlanetViewModel { BodyId = 4, Name = "Byeia 4", PlanetKind = BodyKinds.Icy, SignalCount = 1 };
        four.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "frigus", Name = "Tussock Frigus", BiologyType = "Tussock", IsPrediction = true,
            Type = OrganicSignalViewModel.PartialPredictionType, Value = 1_000_000
        });
        planets.Add(four);

        return planets;
    }

    [Fact]
    public void Row_IsPartialPrediction_OnlyForTheShownPartialLabel()
    {
        var rows = PlanetsWithPartialPredictions().SelectMany(p => p.Signals).ToArray();

        Assert.Equal(new[] { "Fonticulua Campestris", "Tussock Frigus" }, Names(rows.Where(r => r.IsPartialPrediction)));
        Assert.Equal("Predicted (partial)", rows.Single(r => r.Name == "Fonticulua Campestris").StatusText);
        // A partial prediction ruled out by DSS is shown as excluded, not as partial
        Assert.False(new OrganicSignalViewModel
        {
            IsPrediction = true, IsExcluded = true, Type = OrganicSignalViewModel.PartialPredictionType
        }.IsPartialPrediction);
    }

    [Fact]
    public void Filter_HidesOnlyPartialPredictions()
    {
        var cards = ExobiologyFilter.Apply(PlanetsWithPartialPredictions(), null, null, null, null,
            hideExcluded: false, hidePartialPredictions: true);

        // Full predictions, exclusions and sampled species stay
        Assert.Equal(new[] { "Byeia 2", "Byeia 3", "Byeia 4" }, cards.Select(c => c.Name));
        Assert.Equal(new[] { "Bacterium Aurasus", "Stratum Tectonicas" }, Names(cards[0].Collected));
        Assert.Equal(new[] { "Bacterium Cerbrus", "Osseus Discus" }, Names(cards[1].NotCollected));
        // Without filters the body keeps its card, with nothing listed
        Assert.Empty(cards[2].NotCollected);
    }

    [Fact]
    public void Filter_ShowsPartialPredictionsByDefault()
    {
        var cards = ExobiologyFilter.Apply(PlanetsWithPartialPredictions(), null, null, null, null, hideExcluded: false);

        Assert.Equal(new[] { "Bacterium Cerbrus", "Osseus Discus", "Fonticulua Campestris" }, Names(cards[1].NotCollected));
        Assert.Equal(new[] { "Tussock Frigus" }, Names(cards[2].NotCollected));
    }

    [Fact]
    public void Filter_HidePartialPredictions_WithAFilter_DropsPlanetsLeftEmpty()
    {
        var cards = ExobiologyFilter.Apply(PlanetsWithPartialPredictions(), null, ExobiologyFilter.StatusNotCollected, null, null,
            hideExcluded: false, hidePartialPredictions: true);

        Assert.Equal(new[] { "Byeia 3" }, cards.Select(c => c.Name));
    }

    [Fact]
    public void Page_HidesPartialPredictionsWhenTheSettingIsOn()
    {
        using var vm = CreateViewModel(new AppSettings { HidePartialPredictions = true });

        vm.Apply(PlanetsWithPartialPredictions());

        Assert.True(vm.HidePartialPredictions);
        Assert.Equal(new[] { "Bacterium Cerbrus", "Osseus Discus" }, Names(vm.Planets.Single(c => c.Name == "Byeia 3").NotCollected));
        Assert.Empty(vm.Planets.Single(c => c.Name == "Byeia 4").NotCollected);
    }

    [Fact]
    public void Page_SavedSettings_ShowAndHidePartialPredictions()
    {
        using var vm = CreateViewModel();
        vm.Apply(PlanetsWithPartialPredictions());
        Assert.Equal(3, vm.Planets.Single(c => c.Name == "Byeia 3").NotCollected.Count);

        vm.ApplySettings(new AppSettings { HidePartialPredictions = true });
        Assert.Equal(new[] { "Bacterium Cerbrus", "Osseus Discus" }, Names(vm.Planets.Single(c => c.Name == "Byeia 3").NotCollected));

        vm.ApplySettings(new AppSettings { HidePartialPredictions = true, HideExcludedSignals = true });
        Assert.Equal(new[] { "Bacterium Cerbrus" }, Names(vm.Planets.Single(c => c.Name == "Byeia 3").NotCollected));

        vm.ApplySettings(new AppSettings());
        Assert.Equal(3, vm.Planets.Single(c => c.Name == "Byeia 3").NotCollected.Count);
    }

    // Body 5: one full prediction and one partial one, with the range worked out with and without the partial
    private static OrganicPlanetViewModel PlanetWithPartialValue()
    {
        var five = new OrganicPlanetViewModel
        {
            BodyId = 5, Name = "Byeia 5", PlanetKind = BodyKinds.Icy, SignalCount = 2,
            ValueText = "1.69 M - 108.45 M", ValueTextWithoutPartial = "1.69 M - 8.45 M"
        };
        five.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "cerbrus", Name = "Bacterium Cerbrus", BiologyType = "Bacterium", GenusId = "bacterium",
            IsPrediction = true, Type = OrganicSignalViewModel.PredictedType, Value = 1_689_800
        });
        five.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "tectonicas", Name = "Stratum Tectonicas", BiologyType = "Stratum", GenusId = "stratum",
            IsPrediction = true, Type = OrganicSignalViewModel.PartialPredictionType, Value = 19_010_000
        });
        return five;
    }

    [Fact]
    public void Card_HiddenPartialPredictions_LeaveTheValueAndTheSpeciesCount()
    {
        var shown = Assert.Single(ExobiologyFilter.Apply([PlanetWithPartialValue()], null, null, null, null, hideExcluded: false));
        var hidden = Assert.Single(ExobiologyFilter.Apply([PlanetWithPartialValue()], null, null, null, null,
            hideExcluded: false, hidePartialPredictions: true));

        Assert.Equal("Range: 1.69 M - 108.45 M", shown.ValueText);
        Assert.Equal(2, shown.SpeciesCount);
        Assert.Equal("Range: 1.69 M - 8.45 M", hidden.ValueText);
        Assert.Equal(1, hidden.SpeciesCount);
    }

    [Fact]
    public void Planet_WithoutPartialPredictions_HasOneValue()
    {
        var planet = Planets()[0];

        Assert.Null(planet.ValueTextWithoutPartial);
        Assert.Equal("1 M - 95 M", planet.ValueTextFor(hidePartialPredictions: true));
        Assert.Equal("1 M - 95 M", planet.ValueTextFor(hidePartialPredictions: false));
    }

    [Fact]
    public void SortByValue_IgnoresHiddenPartialPredictions()
    {
        // Byeia 5's best species is a partial prediction (19 M); Byeia 3's best is 1.69 M
        IReadOnlyList<OrganicPlanetViewModel> planets = [Planets()[1], PlanetWithPartialValue()];

        var shown = ExobiologyFilter.Apply(planets, null, null, null, ExobiologyFilter.SortValue, hideExcluded: false);
        Assert.Equal(new[] { "Byeia 5", "Byeia 3" }, shown.Select(c => c.Name));

        // Without it Byeia 5 is worth 1.69 M too: the name decides
        var hidden = ExobiologyFilter.Apply([PlanetWithPartialValue(), Planets()[1]], null, null, null, ExobiologyFilter.SortValue,
            hideExcluded: false, hidePartialPredictions: true);
        Assert.Equal(new[] { "Byeia 3", "Byeia 5" }, hidden.Select(c => c.Name));
    }

    [Fact]
    public void Page_TogglingPartialPredictions_UpdatesTheSpeciesAndTheValues()
    {
        using var vm = CreateViewModel();
        vm.Apply([.. PlanetsWithPartialPredictions(), PlanetWithPartialValue()]);

        // 2 sampled + Cerbrus + Campestris + Frigus + Byeia 5's two
        Assert.Equal(7, vm.SpeciesCount);
        Assert.Equal("Range: 1.69 M - 108.45 M", vm.Planets.Single(c => c.Name == "Byeia 5").ValueText);

        vm.ApplySettings(new AppSettings { HidePartialPredictions = true });
        Assert.Equal(4, vm.SpeciesCount);
        Assert.Equal("Range: 1.69 M - 8.45 M", vm.Planets.Single(c => c.Name == "Byeia 5").ValueText);
        Assert.Equal(1, vm.Planets.Single(c => c.Name == "Byeia 5").SpeciesCount);

        vm.ApplySettings(new AppSettings());
        Assert.Equal(7, vm.SpeciesCount);
        Assert.Equal("Range: 1.69 M - 108.45 M", vm.Planets.Single(c => c.Name == "Byeia 5").ValueText);
    }

    [Fact]
    public void Page_UnchangedSettings_DoNotRebuildTheCards()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());
        var before = vm.Planets.ToArray();

        vm.ApplySettings(new AppSettings());

        Assert.Equal(before, vm.Planets);
    }

    [Fact]
    public void Filter_ByStatusTypeAndSearch()
    {
        var notCollected = ExobiologyFilter.Apply(Planets(), null, ExobiologyFilter.StatusNotCollected, null, null, false);
        Assert.Equal(new[] { "Byeia 3" }, notCollected.Select(c => c.Name));

        var bacteria = ExobiologyFilter.Apply(Planets(), null, null, "Bacterium", null, false);
        Assert.Equal(new[] { "Bacterium Aurasus" }, Names(bacteria[0].Collected));
        Assert.Equal(new[] { "Bacterium Cerbrus" }, Names(bacteria[1].NotCollected));

        var bySpecies = ExobiologyFilter.Apply(Planets(), "tecton", null, null, null, false);
        Assert.Equal(new[] { "Stratum Tectonicas" }, Names(Assert.Single(bySpecies).Collected));

        // A planet name shows the whole planet
        var byPlanet = ExobiologyFilter.Apply(Planets(), "byeia 3", null, null, null, false);
        Assert.Equal(2, Assert.Single(byPlanet).NotCollectedCount);
    }

    [Fact]
    public void Filter_SortsByValue()
    {
        var cards = ExobiologyFilter.Apply(Planets(), null, null, null, ExobiologyFilter.SortValue, false);

        // Excluded species don't count: 19 M on body 2 beats 1.7 M on body 3
        Assert.Equal(new[] { "Byeia 2", "Byeia 3" }, cards.Select(c => c.Name));
    }

    [Fact]
    public void Genera_ForTheTypeFilter()
        => Assert.Equal(new[] { "All", "Bacterium", "Osseus", "Stratum" }, ExobiologyFilter.Genera(Planets()));

    [Fact]
    public void Page_ShowsTheSystemSummary()
    {
        using var vm = CreateViewModel();

        vm.Apply(Planets());

        Assert.Equal(2, vm.PlanetCount);
        Assert.Equal(4, vm.SignalCount);
        Assert.Equal(3, vm.SpeciesCount);
        Assert.Equal("1 / 4", vm.SamplesText);
        Assert.Equal("25%", vm.CompletionText);
        Assert.Equal(90, vm.CompletionAngle);
        Assert.True(vm.HasBiologicalSignals);
        Assert.Equal(new[] { "All", "Bacterium", "Osseus", "Stratum" }, vm.Genera);
    }

    [Fact]
    public void Page_KeepsOpenRowsAndClosedPlanetsAcrossJournalUpdates()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());

        vm.Planets[0].Collected[1].IsExpanded = true; // Stratum Tectonicas
        vm.Planets[1].IsExpanded = false;

        // Every journal line rebuilds the rows
        vm.Apply(Planets());

        Assert.True(vm.Planets[0].Collected[1].IsExpanded);
        Assert.False(vm.Planets[0].Collected[0].IsExpanded);
        Assert.False(vm.Planets[1].IsExpanded);
        Assert.True(vm.Planets[0].IsExpanded);
    }

    [Fact]
    public void Card_GroupsStartOpen()
    {
        var card = ExobiologyFilter.Apply(Planets(), null, null, null, null, false)[0];

        Assert.True(card.IsCollectedExpanded);
        Assert.True(card.IsNotCollectedExpanded);
    }

    [Fact]
    public void Card_NothingCollected_StartsWithTheCollectedGroupClosed()
    {
        var card = ExobiologyFilter.Apply(Planets(), null, null, null, null, false)[1]; // Byeia 3

        Assert.False(card.HasCollected);
        Assert.False(card.IsCollectedExpanded);
        Assert.True(card.IsNotCollectedExpanded);
    }

    [Fact]
    public void Page_NothingCollected_KeepsTheCollectedGroupClosed_UntilTheFirstSample()
    {
        var expansion = new MemoryExpansionStore();
        using var vm = CreateViewModel(expansion: expansion);
        var planets = Planets();
        vm.Show(42, planets);

        Assert.True(vm.Planets[0].IsCollectedExpanded);
        Assert.False(vm.Planets[1].IsCollectedExpanded);
        Assert.True(vm.Planets[1].IsNotCollectedExpanded);

        // Closed because it is empty, not by the commander: nothing is stored
        Assert.Empty(expansion.Keys);

        // Every journal line rebuilds the cards: still empty, still closed
        vm.Apply(planets);
        Assert.False(vm.Planets[1].IsCollectedExpanded);

        // The first sample on Byeia 3 opens the group
        var three = planets[1];
        three.Signals.Add(new OrganicSignalViewModel
        {
            SpeciesId = "fonticulua", Name = "Fonticulua Segmentatus", BiologyType = "Fonticulua", CollectedCount = 1, Value = 19_010_800
        });
        vm.Apply(planets);

        Assert.True(vm.Planets[1].HasCollected);
        Assert.True(vm.Planets[1].IsCollectedExpanded);
    }

    [Fact]
    public void Page_StatusFilterNotCollected_ClosesTheEmptyCollectedGroup_AndAllOpensItAgain()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());

        vm.SelectedStatus = ExobiologyFilter.StatusNotCollected;
        Assert.All(vm.Planets, card => Assert.False(card.IsCollectedExpanded));

        vm.SelectedStatus = ExobiologyFilter.All;
        Assert.True(vm.Planets[0].IsCollectedExpanded);
    }

    [Fact]
    public void Card_GroupPills_CountTheSpeciesOfEachGroup()
    {
        var cards = ExobiologyFilter.Apply(Planets(), null, null, null, null, false);

        Assert.Equal("2 species", cards[0].CollectedSummary);
        Assert.Equal("0 species", cards[0].NotCollectedSummary);
        Assert.Equal("0 species", cards[1].CollectedSummary);
        Assert.Equal($"{cards[1].NotCollectedCount} species", cards[1].NotCollectedSummary);
    }

    [Fact]
    public void Page_KeepsClosedGroupsAcrossJournalUpdates()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());

        vm.Planets[0].IsCollectedExpanded = false;
        vm.Planets[1].IsNotCollectedExpanded = false;

        // Every journal line rebuilds the cards
        vm.Apply(Planets());

        Assert.False(vm.Planets[0].IsCollectedExpanded);
        Assert.True(vm.Planets[0].IsNotCollectedExpanded);
        Assert.False(vm.Planets[1].IsCollectedExpanded); // nothing collected on Byeia 3
        Assert.False(vm.Planets[1].IsNotCollectedExpanded);

        // Opening a group again is remembered too
        vm.Planets[0].IsCollectedExpanded = true;
        vm.SearchText = "Byeia";

        Assert.True(vm.Planets[0].IsCollectedExpanded);
        Assert.False(vm.Planets[1].IsNotCollectedExpanded);
    }

    [Fact]
    public void Page_ClosingAGroupLeavesThePlanetOpen()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());

        vm.Planets[0].IsCollectedExpanded = false;
        vm.Apply(Planets());

        Assert.True(vm.Planets[0].IsExpanded);
        Assert.False(vm.Planets[0].IsCollectedExpanded);
    }

    [Fact]
    public void Page_NoMatch_ShowsTheEmptyState()
    {
        using var vm = CreateViewModel();
        vm.Apply(Planets());

        vm.SearchText = "Tussock";

        Assert.Empty(vm.Planets);
        Assert.True(vm.HasNoResults);
    }

    [Fact]
    public void Page_KeepsItsButtons_ForTheNextVisitAndRun()
    {
        var expansion = new MemoryExpansionStore();
        using (var vm = CreateViewModel(expansion: expansion))
        {
            vm.Show(42, Planets());
            vm.Planets[0].IsExpanded = false;
            vm.Planets[1].IsNotCollectedExpanded = false;
            vm.Planets[1].NotCollected[0].IsExpanded = true;
        }

        // A page built again (another run) in the same system opens and closes the same buttons
        using var again = CreateViewModel(expansion: expansion);
        again.Show(42, Planets());

        Assert.False(again.Planets[0].IsExpanded);
        Assert.True(again.Planets[0].IsCollectedExpanded);
        Assert.True(again.Planets[1].IsExpanded);
        Assert.False(again.Planets[1].IsCollectedExpanded); // nothing collected on Byeia 3
        Assert.False(again.Planets[1].IsNotCollectedExpanded);
        Assert.True(again.Planets[1].NotCollected[0].IsExpanded);
        Assert.False(again.Planets[0].Collected[0].IsExpanded);
    }

    [Fact]
    public void Page_StoresOnlyTheButtonsMovedFromTheirDefault()
    {
        var expansion = new MemoryExpansionStore();
        using var vm = CreateViewModel(expansion: expansion);
        vm.Show(42, Planets());

        vm.Planets[0].IsCollectedExpanded = false;
        vm.Planets[1].NotCollected[0].IsExpanded = true;
        Assert.Equal(2, expansion.Keys.Count);
        Assert.False(expansion.Keys[ExobiologyViewModel.ExpansionKey(42, ExobiologyViewModel.CollectedPart, "2")]);

        vm.Planets[0].IsCollectedExpanded = true;
        vm.Planets[1].NotCollected[0].IsExpanded = false;
        Assert.Empty(expansion.Keys);
    }

    [Fact]
    public void Page_NewSystem_StartsAtTheDefaults_AndForgetsTheOldOne()
    {
        var expansion = new MemoryExpansionStore();
        using var vm = CreateViewModel(expansion: expansion);
        vm.Show(42, Planets());
        vm.Planets[0].IsExpanded = false;

        vm.Show(43, Planets());

        Assert.All(vm.Planets, card => Assert.True(card.IsExpanded));
        Assert.Empty(expansion.Keys);

        // Closed in the new system: stored for it
        vm.Planets[1].IsExpanded = false;
        Assert.Equal(new[] { ExobiologyViewModel.ExpansionKey(43, ExobiologyViewModel.PlanetPart, "3") }, expansion.Keys.Keys);
    }

    private static ExobiologyViewModel CreateViewModel(AppSettings? settings = null, IExpansionStateStore? expansion = null) =>
        new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), new EmptyCatalog(),
            new Settings(settings ?? new AppSettings()), new Paths(), expansion ?? new MemoryExpansionStore());

    private sealed class EmptyCatalog : IGenusCatalog
    {
        public Task<IReadOnlyList<Genus>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Genus>>([]);

        public Task<IReadOnlyDictionary<string, Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, Genus>>(new Dictionary<string, Genus>());
    }

    private sealed class Settings(AppSettings saved) : ISettingsStorage
    {
        public event Action<AppSettings>? SettingsSaved { add { } remove { } }
        public Task SaveAsync(string filePath, AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AppSettings> LoadAsync(string filePath, CancellationToken cancellationToken = default) => Task.FromResult(saved);
        public AppSettings Load(string filePath) => saved;
    }

    private sealed class Paths : IPathFinder
    {
        public string GetPathToLogs() => "logs";
        public string GetConfigPath() => "config.json";
    }

    [Theory]
    [InlineData(-1, "0/3", false, false, false)]
    [InlineData(0, "0/3", false, false, false)]
    [InlineData(1, "1/3", true, false, false)]
    [InlineData(2, "2/3", true, true, false)]
    [InlineData(3, "3/3", true, true, true)]
    [InlineData(5, "3/3", true, true, true)]
    public void Row_SampleProgress_FillsOneSegmentPerSample(int collected, string text, bool first, bool second, bool third)
    {
        var row = new OrganicSignalViewModel { CollectedCount = collected };

        Assert.Equal(text, row.SampleProgressText);
        Assert.Equal(first, row.HasFirstSample);
        Assert.Equal(second, row.HasSecondSample);
        Assert.Equal(third, row.HasThirdSample);
        Assert.InRange(row.SamplesTaken, 0, OrganicSignalViewModel.SamplesPerSpecies);
    }

    [Fact]
    public void Row_SamplesText_IsClampedToTheSampleCount()
    {
        Assert.Equal("3 / 3", new OrganicSignalViewModel { CollectedCount = 4 }.SamplesText);
        Assert.Equal("0 / 3", new OrganicSignalViewModel { CollectedCount = -2 }.SamplesText);
    }
}
