using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Types;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Presentation.ViewModels.System;
using Genus = ED.Assistant.Data.Biology.Genus;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The exobiology &amp; explorer popup's species still to collect, from the Exobiology page's builder.</summary>
public sealed class OverlaySpeciesTests
{
    private const string Bio = "$SAA_SignalType_Biological;";

    private static OrganicPlanetViewModel Planet(params OrganicSignalViewModel[] signals)
    {
        var planet = new OrganicPlanetViewModel { BodyId = 5, Name = "Tir A 5", SignalCount = signals.Length };
        foreach (var signal in signals)
            planet.Signals.Add(signal);
        return planet;
    }

    [Fact]
    public void Predicted_AsOnTheExobiologyPage()
    {
        // Tir A 5: one signal, Bacterium Cerbrus predicted, nothing sampled yet
        var list = OverlaySpeciesBuilder.From(Planet(new OrganicSignalViewModel
        {
            SpeciesId = "cerbrus", Name = "Bacterium Cerbrus", IsPrediction = true,
            Type = OrganicSignalViewModel.PredictedType, Value = 1_689_800, BaseValue = "1.69 M", Distance = "500 m"
        }));

        var line = Assert.Single(list.Items);
        Assert.Equal(new OverlaySpecies("Bacterium Cerbrus", "Predicted", "1.69 M · 500 m", false), line);
        Assert.False(list.HasMore);
    }

    [Fact]
    public void MostValuableFirst_WithoutCollectedExcludedPossibleOrPlaceholder()
    {
        var list = OverlaySpeciesBuilder.From(Planet(
            new OrganicSignalViewModel { SpeciesId = "a", Name = "Bacterium Aurasus", CollectedCount = 3, Value = 1_000_000 },
            new OrganicSignalViewModel { SpeciesId = "o", Name = "Osseus Discus", IsPrediction = true, IsExcluded = true, Type = "Excluded by DSS", Value = 12_934_900 },
            new OrganicSignalViewModel { SpeciesId = "c", Name = "Bacterium Cerbrus", IsPrediction = true, Type = OrganicSignalViewModel.PredictedType, Value = 1_689_800 },
            new OrganicSignalViewModel { SpeciesId = "f", Name = "Fonticulua Campestris", IsPrediction = true, Type = OrganicSignalViewModel.PartialPredictionType, Value = 1_000_000 },
            new OrganicSignalViewModel { SpeciesId = "t", Name = "Stratum Tectonicas", CollectedCount = 1, Value = 19_010_000 },
            new OrganicSignalViewModel { Type = "Fungoida", Name = "—" },
            new OrganicSignalViewModel { Type = "Biological", Name = "—" }));

        // The partial prediction ("Possible") is left out
        Assert.Equal(new[] { "Stratum Tectonicas", "Bacterium Cerbrus", "Fungoida (species unknown)" },
            list.Items.Select(s => s.Name));
        Assert.Equal(new[] { "1/3", "Predicted", "Genus" }, list.Items.Select(s => s.Status));
        Assert.True(list.Items[0].IsInProgress);
        Assert.False(list.Items[2].HasDetail);
        Assert.False(list.HasMore);
    }

    [Fact]
    public void GreenFirst_ThenYellow_ThenTheRest_EachMostValuableFirst()
    {
        var list = OverlaySpeciesBuilder.From(Planet(
            new OrganicSignalViewModel { SpeciesId = "1", Name = "Other low", IsPrediction = true, Type = "Predicted", Value = 1_000_000 },
            new OrganicSignalViewModel { SpeciesId = "2", Name = "Medium low", IsPrediction = true, Type = "Predicted", Value = 5_000_000 },
            new OrganicSignalViewModel { SpeciesId = "3", Name = "High low", IsPrediction = true, Type = "Predicted", Value = 10_000_001 },
            new OrganicSignalViewModel { SpeciesId = "4", Name = "Other high (sampling)", CollectedCount = 2, Value = 4_999_999 },
            new OrganicSignalViewModel { SpeciesId = "5", Name = "Medium high", IsPrediction = true, Type = "Predicted", Value = 10_000_000 },
            new OrganicSignalViewModel { SpeciesId = "6", Name = "High high", IsPrediction = true, Type = "Predicted", Value = 19_010_000 }));

        // Only the first four are shown: the green ones, then the yellow ones
        Assert.Equal(new[] { "High high", "High low", "Medium high", "Medium low" }, list.Items.Select(s => s.Name));
        Assert.Equal(new[] { OverlayValueTier.High, OverlayValueTier.High, OverlayValueTier.Medium, OverlayValueTier.Medium },
            list.Items.Select(s => s.Tier));
        Assert.Equal(2, list.More);
        Assert.True(list.Items[0].IsHighValue && !list.Items[0].IsMediumValue);
        Assert.True(list.Items[2].IsMediumValue && !list.Items[2].IsHighValue);
    }

    [Fact]
    public void OtherTier_MostValuableFirst_SampledFirstAtEqualValue()
    {
        var list = OverlaySpeciesBuilder.From(Planet(
            new OrganicSignalViewModel { SpeciesId = "a", Name = "Predicted 2 M", IsPrediction = true, Type = "Predicted", Value = 2_000_000 },
            new OrganicSignalViewModel { SpeciesId = "b", Name = "Sampled 1 M", CollectedCount = 1, Value = 1_000_000 },
            new OrganicSignalViewModel { SpeciesId = "c", Name = "Predicted 1 M", IsPrediction = true, Type = "Predicted", Value = 1_000_000 }));

        Assert.Equal(new[] { "Predicted 2 M", "Sampled 1 M", "Predicted 1 M" }, list.Items.Select(s => s.Name));
        Assert.All(list.Items, s => Assert.Equal(OverlayValueTier.Other, s.Tier));
        Assert.All(list.Items, s => Assert.False(s.IsHighValue || s.IsMediumValue));
    }

    [Theory]
    [InlineData(4_999_999, false, OverlayValueTier.Other)]
    [InlineData(5_000_000, false, OverlayValueTier.Medium)]
    [InlineData(10_000_000, false, OverlayValueTier.Medium)]
    [InlineData(10_000_001, false, OverlayValueTier.High)]
    [InlineData(19_010_000, true, OverlayValueTier.Other)]
    public void Tier_IsTheExobiologyPagesValueColour(long value, bool excluded, OverlayValueTier tier)
    {
        Assert.Equal(tier, OverlaySpeciesBuilder.Tier(new OrganicSignalViewModel { Value = value, IsExcluded = excluded }));
    }

    [Fact]
    public void ManySpecies_AreCapped_TheRestCounted()
    {
        var signals = Enumerable.Range(1, 7)
            .Select(i => new OrganicSignalViewModel { SpeciesId = $"s{i}", Name = $"Species {i}", IsPrediction = true, Type = "Predicted", Value = i })
            .ToArray();

        var list = OverlaySpeciesBuilder.From(Planet(signals));

        Assert.Equal(OverlaySpeciesList.MaxShown, list.Items.Count);
        Assert.Equal("Species 7", list.Items[0].Name);
        Assert.Equal((3, "+3 more"), (list.More, list.MoreText));
    }

    [Fact]
    public void NothingKnown_IsAnEmptyList()
    {
        Assert.Same(OverlaySpeciesList.Empty, OverlaySpeciesBuilder.From(Planet(new OrganicSignalViewModel { Type = "Biological", Name = "—" })));
        Assert.False(OverlaySpeciesList.Empty.HasItems);
    }

    [Fact]
    public void FromTheJournal_ASpeciesBeingSampledIsNamed_AndLandsOnItsRow()
    {
        var state = new JournalState { FSDJump = new FSDJumpEvent { StarSystem = "Tir", SystemAddress = 1 } };
        state.FSSSignals[5] = new FSSBodySignalsEvent
            { BodyId = 5, BodyName = "Tir A 5", SystemAddress = 1, Signals = [new SignalItem { TypeId = Bio, Count = 2 }] };
        state.Organics.Add(new ScanOrganicEvent
        {
            BodyId = 5, SystemAddress = 1, SpeciesId = "$Codex_Ent_Bacterial_12_Name;", Species = "Bacterium Cerbrus",
            GenusId = "$Codex_Ent_Bacterial_Genus_Name;", Genus = "Bacterium", ScanType = (string)ScanType.Log
        });

        var species = OverlaySpeciesBuilder.Build(state, Array.Empty<Genus>());
        var display = OverlayExplorationDisplay.From(state, false, default, species);

        var row = Assert.Single(display.Rows);
        var line = Assert.Single(row.Species.Items);
        Assert.Equal(("Bacterium Cerbrus", "1/3", true), (line.Name, line.Status, line.IsInProgress));
    }

    [Fact]
    public void EqualLists_AreEqual_SoAnUnchangedRowIsNotPostedAgain()
    {
        var a = new OverlaySpeciesList([new OverlaySpecies("X", "Predicted", "", false)], 0);
        var b = new OverlaySpeciesList([new OverlaySpecies("X", "Predicted", "", false)], 0);

        Assert.Equal(a, b);
        Assert.Equal(new OverlayBodyRow { BodyId = 1, Species = a }, new OverlayBodyRow { BodyId = 1, Species = b });
        Assert.NotEqual(a, new OverlaySpeciesList([new OverlaySpecies("X", "1/3", "", true)], 0));
    }
}
