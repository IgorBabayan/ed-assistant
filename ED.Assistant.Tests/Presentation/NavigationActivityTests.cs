using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Sidebar badges: species being sampled on Exobiology, active missions on Missions.</summary>
public sealed class NavigationActivityTests
{
    private static ScanOrganicEvent Scan(string type, string species, int body = 1, long system = 10)
        => new() { ScanType = type, SpeciesId = species, BodyId = body, SystemAddress = system };

    [Fact]
    public void NoScans_NothingInProgress()
        => Assert.Equal(0, NavigationActivity.CountSamplesInProgress([]));

    [Fact]
    public void SpeciesLoggedOrSampled_AreInProgress_UntilAnalysed()
    {
        ScanOrganicEvent[] scans =
        [
            Scan("Log", "$Codex_Ent_Bacterial_01_Name;"),
            Scan("Sample", "$Codex_Ent_Bacterial_01_Name;"),
            Scan("Log", "$Codex_Ent_Stratum_02_Name;"),
            Scan("Log", "$Codex_Ent_Tussocks_03_Name;"),
            Scan("Sample", "$Codex_Ent_Tussocks_03_Name;"),
            Scan("Sample", "$Codex_Ent_Tussocks_03_Name;"),
            Scan("Analyse", "$Codex_Ent_Tussocks_03_Name;")
        ];

        Assert.Equal(2, NavigationActivity.CountSamplesInProgress(scans));
    }

    [Fact]
    public void SameSpecies_OnAnotherBody_IsAnotherSample()
    {
        ScanOrganicEvent[] scans =
        [
            Scan("Analyse", "$Codex_Ent_Bacterial_01_Name;", body: 1),
            Scan("Log", "$Codex_Ent_Bacterial_01_Name;", body: 2),
            Scan("Log", "$codex_ent_bacterial_01_name;", body: 2)
        ];

        // The case of the id doesn't make it another species
        Assert.Equal(1, NavigationActivity.CountSamplesInProgress(scans));
    }

    [Fact]
    public void ScansWithoutSpecies_AreIgnored()
        => Assert.Equal(0, NavigationActivity.CountSamplesInProgress([Scan("Log", string.Empty)]));

    [Fact]
    public void From_ReadsTheJournalState()
    {
        var state = new JournalState
        {
            Missions = MissionLog.Empty
                .Accept(new MissionAcceptedEvent { MissionId = 1, LocalisedName = "Deliver gold" })
                .Accept(new MissionAcceptedEvent { MissionId = 2, LocalisedName = "Kill pirates" })
        };
        state.Organics.Add(Scan("Log", "$Codex_Ent_Bacterial_01_Name;"));

        Assert.Equal(new NavigationActivity(SamplesInProgress: 1, ActiveMissions: 2), NavigationActivity.From(state));
        Assert.Equal(NavigationActivity.None, NavigationActivity.From(new JournalState()));
    }
}
