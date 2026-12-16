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

    private static OrganicSignalViewModel Predicted(string name, decimal value, string genus = "", bool excluded = false, string distance = "—") =>
        new()
        {
            SpeciesId = name, Name = name, GenusId = genus, BiologyType = name.Split(' ')[0], IsPrediction = true,
            IsExcluded = excluded, Type = excluded ? "Excluded by DSS" : "Predicted", Value = value, Distance = distance
        };

    private static OrganicSignalViewModel Sampled(string name, decimal value, string genus = "", int samples = 1) =>
        new() { SpeciesId = name, Name = name, GenusId = genus, BiologyType = name.Split(' ')[0], CollectedCount = samples, Value = value };

    private static ExobiologyPlanetCardViewModel Card(params OrganicSignalViewModel[] species)
    {
        var planet = new OrganicPlanetViewModel { BodyId = 7, Name = "Tir 7", SignalCount = species.Length };
        foreach (var s in species)
            planet.Signals.Add(s);
        return Assert.Single(ExobiologyFilter.Apply([planet], null, null, null, null, false));
    }

    // "Stratum[Stratum Paleas, Stratum Tectonicas]" for a group, the name for a species
    private static string[] Rows(IEnumerable<object> rows) =>
    [
        .. rows.Select(r => r is ExobiologySpeciesGroupViewModel g
            ? $"{g.Name}[{string.Join(", ", Names(g.Species))}]"
            : ((OrganicSignalViewModel)r).DisplayName)
    ];

    [Fact]
    public void Species_SampledFirst_ExcludedLast_NotOrderedByValue()
    {
        var ordered = ExobiologyDisplayBuilder.Order(
        [
            Predicted("A low", 1_000_000),
            Predicted("B excluded", 19_010_000, excluded: true),
            Predicted("C high", 19_010_000),
            Sampled("D sampled low", 2_000_000),
            Predicted("E medium", 7_000_000),
            Sampled("F sampled high", 12_000_000)
        ]);

        Assert.Equal(new[] { "D sampled low", "F sampled high", "A low", "C high", "E medium", "B excluded" },
            ordered.Select(s => s.Name));
    }

    [Fact]
    public void Group_SpeciesOfOneGenus_InBothSections_KeepingTheOrder()
    {
        var card = Card(
            Sampled("Bacterium Aurasus", 1_000_000, "bacterium"),
            Predicted("Bacterium Cerbrus", 1_689_800, "bacterium"),
            Predicted("Stratum Paleas", 1_362_000, "stratum"),
            Predicted("Tussock Frigus", 1_000_000, "tussock"),
            Predicted("Stratum Tectonicas", 19_010_800, "stratum"));

        // A genus split over the two sections is no group: one species in each
        Assert.Equal(new[] { "Bacterium Aurasus" }, Rows(card.CollectedRows));
        Assert.Equal(new[] { "Bacterium Cerbrus", "Stratum[Stratum Paleas, Stratum Tectonicas]", "Tussock Frigus" },
            Rows(card.NotCollectedRows));

        // The pill still counts species, not rows
        Assert.Equal("4 species", card.NotCollectedSummary);

        Assert.Equal(new[] { "Osseus[Osseus Discus, Osseus Fractus]" },
            Rows(Card(Sampled("Osseus Discus", 12_934_900, "osseus"), Sampled("Osseus Fractus", 4_027_800, "osseus")).CollectedRows));
    }

    [Fact]
    public void Group_ShowsTheRangeOfValues()
    {
        var group = Assert.IsType<ExobiologySpeciesGroupViewModel>(Assert.Single(Card(
            Predicted("Stratum Tectonicas", 19_010_800, "stratum", distance: "500 m"),
            Predicted("Stratum Paleas", 1_362_000, "stratum", distance: "500 m"),
            Predicted("Stratum Unknown", 0, "stratum")).NotCollectedRows));

        Assert.Equal("Stratum", group.Name);
        Assert.Equal("3 species", group.CountText);
        Assert.Equal("1.36 M - 19.01 M", group.ValueText);
        Assert.Equal("500 m", group.Distance);
        Assert.True(group.IsHighValue);
        Assert.False(group.IsExpanded);
    }

    [Theory]
    [InlineData(1_362_000, 1_362_000, "1.36 M", false, false)]
    [InlineData(1_000_000, 4_999_999, "1 M - 5 M", false, false)]
    [InlineData(1_000_000, 10_000_000, "1 M - 10 M", true, false)]
    [InlineData(1_000_000, 10_000_001, "1 M - 10 M", false, true)]
    [InlineData(0, 0, "—", false, false)]
    public void Group_ValueAndColour(long one, long two, string text, bool medium, bool high)
    {
        var group = new ExobiologySpeciesGroupViewModel("stratum",
            [Predicted("Stratum Paleas", one), Predicted("Stratum Tectonicas", two)]);

        Assert.Equal(text, group.ValueText);
        Assert.Equal(medium, group.IsMediumValue);
        Assert.Equal(high, group.IsHighValue);
    }

    [Fact]
    public void Group_ExcludedSpecies_AreLeftOutOfTheRange_UnlessAllAre()
    {
        var mixed = new ExobiologySpeciesGroupViewModel("stratum",
        [
            Predicted("Stratum Paleas", 1_362_000), Predicted("Stratum Limaxus", 1_500_000),
            Predicted("Stratum Tectonicas", 19_010_800, excluded: true)
        ]);
        Assert.False(mixed.IsExcluded);
        Assert.Equal("1.36 M - 1.5 M", mixed.ValueText);

        var excluded = new ExobiologySpeciesGroupViewModel("stratum",
            [Predicted("Stratum Paleas", 1_362_000, excluded: true), Predicted("Stratum Tectonicas", 19_010_800, excluded: true)]);
        Assert.True(excluded.IsExcluded);
        Assert.Equal("1.36 M - 19.01 M", excluded.ValueText);
        Assert.False(excluded.IsHighValue);
    }

    [Fact]
    public void Group_GoesByTheGenus_NotByTheFirstWord()
    {
        var card = Card(
            Predicted("Roseum Anemone", 1_499_900, "sphere"),
            Predicted("Roseum Bioluminescent Anemone", 1_499_900, "sphere"),
            Predicted("Roseum Brain Tree", 1_593_700, "brancae"),
            Predicted("Roseum Sinuous Tubers", 1_514_500, "tube"),
            Predicted("Viride Brain Tree", 1_593_700, "brancae"));

        Assert.Equal(new[]
        {
            "Anemone[Roseum Anemone, Roseum Bioluminescent Anemone]",
            "Brain Tree[Roseum Brain Tree, Viride Brain Tree]",
            "Roseum Sinuous Tubers"
        }, Rows(card.NotCollectedRows));
    }

    [Fact]
    public void Group_OfOneSpeciesInTwoVariants_IsNamedAfterTheGenus()
        => Assert.Equal("Stratum", new ExobiologySpeciesGroupViewModel("stratum",
            [Sampled("Stratum Tectonicas", 19_010_800), Sampled("Stratum Tectonicas", 19_010_800)]).Name);

    [Fact]
    public void Group_UnknownGenus_StaysAsRows()
        => Assert.Equal(2, Card(new OrganicSignalViewModel { Type = "Fungoida" }, new OrganicSignalViewModel { Type = "Osseus" })
            .NotCollectedRows.OfType<OrganicSignalViewModel>().Count());

    [Fact]
    public void Page_RemembersTheOpenedGroups_AndTheirRows()
    {
        static IReadOnlyList<OrganicPlanetViewModel> Build()
        {
            var planet = new OrganicPlanetViewModel { BodyId = 7, Name = "Tir 7", SignalCount = 1 };
            planet.Signals.Add(Predicted("Stratum Paleas", 1_362_000, "stratum"));
            planet.Signals.Add(Predicted("Stratum Tectonicas", 19_010_800, "stratum"));
            return [planet];
        }

        static ExobiologySpeciesGroupViewModel Group(ExobiologyViewModel page) =>
            Assert.IsType<ExobiologySpeciesGroupViewModel>(Assert.Single(page.Planets[0].NotCollectedRows));

        var expansion = new MemoryExpansionStore();
        using (var vm = CreateViewModel(expansion: expansion))
        {
            vm.Show(42, Build());
            Group(vm).IsExpanded = true;
            Group(vm).Species[1].IsExpanded = true;

            // Every journal line rebuilds the groups
            vm.Apply(Build());
            Assert.True(Group(vm).IsExpanded);
            Assert.True(Group(vm).Species[1].IsExpanded);
        }

        // The next run
        using var again = CreateViewModel(expansion: expansion);
        again.Show(42, Build());
        Assert.True(Group(again).IsExpanded);

        // Closed again: back to the default, nothing kept
        Group(again).Species[1].IsExpanded = false;
        Group(again).IsExpanded = false;
        Assert.Empty(expansion.Keys);

        // Another system starts with it closed
        Group(again).IsExpanded = true;
        again.Show(43, Build());
        Assert.False(Group(again).IsExpanded);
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
