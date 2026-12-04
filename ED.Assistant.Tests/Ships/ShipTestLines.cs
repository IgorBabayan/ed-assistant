namespace ED.Assistant.Tests.Ships;

/// <summary>Journal lines of a Krait Mk II, as the game writes them (trimmed to a few modules).</summary>
internal static class ShipTestLines
{
    public const string Loadout =
        """
        {"timestamp":"2026-01-01T10:00:00Z","event":"Loadout","Ship":"krait_mkii","ShipID":12,"ShipName":"Night Owl","ShipIdent":"KR-02T",
        "HullValue":42000000,"ModulesValue":170400000,"HullHealth":0.83,"UnladenMass":512.6,"CargoCapacity":128,"MaxJumpRange":31.254,
        "FuelCapacity":{"Main":32.0,"Reserve":0.63},"Rebuy":10620000,
        "Modules":[
          {"Slot":"MediumHardpoint1","Item":"hpt_pulselaser_gimbal_medium","On":true,"Priority":0,"Health":1.0,"Value":35400},
          {"Slot":"LargeHardpoint1","Item":"hpt_multicannon_fixed_large","On":true,"Priority":0,"Health":0.9,"Value":140400},
          {"Slot":"TinyHardpoint1","Item":"hpt_heatsinklauncher_turret_tiny","On":true,"Priority":0,"Health":1.0,"Value":3500},
          {"Slot":"TinyHardpoint2","Item":"hpt_shieldbooster_size0_class5","On":true,"Priority":0,"Health":1.0,"Value":281000},
          {"Slot":"PaintJob","Item":"paintjob_krait_mkii_vibrant_blue","On":true,"Priority":1,"Health":1.0},
          {"Slot":"Armour","Item":"krait_mkii_armour_grade3","On":true,"Priority":1,"Health":1.0,"Value":13800000},
          {"Slot":"FrameShiftDrive","Item":"int_hyperdrive_size5_class5","On":true,"Priority":0,"Health":1.0,"Value":5103950,
            "Engineering":{"Engineer":"Felicity Farseer","EngineerID":300100,"BlueprintID":128673694,"BlueprintName":"FSD_LongRange","Level":5,"Quality":1.0,
              "ExperimentalEffect":"special_fsd_heavy","ExperimentalEffect_Localised":"Mass Manager",
              "Modifiers":[{"Label":"FSDOptimalMass","Value":1501.5,"OriginalValue":1050.0,"LessIsGood":0}]}},
          {"Slot":"PowerPlant","Item":"int_powerplant_size7_class5","On":true,"Priority":1,"Health":1.0,"Value":51289640},
          {"Slot":"Slot01_Size6","Item":"int_shieldgenerator_size6_class5_strong","On":true,"Priority":0,"Health":1.0,"Value":7614000},
          {"Slot":"Slot02_Size6","Item":"int_dronecontrol_prospector_size3_class5","On":false,"Priority":2,"Health":1.0,"Value":48600},
          {"Slot":"Military01","Item":"int_hullreinforcement_size5_class2","On":true,"Priority":1,"Health":1.0,"Value":450000},
          {"Slot":"PlanetaryApproachSuite","Item":"int_planetapproachsuite_advanced","On":true,"Priority":1,"Health":1.0}
        ]}
        """;

    public const string StoredShips =
        """
        {"timestamp":"2026-01-01T10:05:00Z","event":"StoredShips","StationName":"Jameson Memorial","MarketID":128666762,"StarSystem":"Shinrarta Dezhra",
        "ShipsHere":[{"ShipID":3,"ShipType":"asp","Name":"Long Way","Value":18000000,"Hot":false}],
        "ShipsRemote":[{"ShipID":7,"ShipType":"anaconda","ShipType_Localised":"Anaconda","StarSystem":"Sol","ShipMarketID":128016640,"TransferPrice":2400000,"TransferTime":3600,"Value":400000000,"Hot":true}]}
        """;

    /// <summary>Takes the Asp Explorer (3) out of the shipyard and leaves the Krait (12) there.</summary>
    public const string SwapToAsp =
        """{"timestamp":"2026-01-01T10:06:00Z","event":"ShipyardSwap","ShipType":"asp","ShipType_Localised":"Asp Explorer","ShipID":3,"StoreOldShip":"Krait_MkII","StoreShipID":12,"MarketID":128666762}""";

    public const string SellAnaconda =
        """{"timestamp":"2026-01-01T10:07:00Z","event":"ShipyardSell","ShipType":"anaconda","SellShipID":7,"ShipPrice":360000000,"System":"Sol","MarketID":128666762}""";

    public const string TransferAnaconda =
        """{"timestamp":"2026-01-01T10:07:00Z","event":"ShipyardTransfer","ShipType":"anaconda","ShipID":7,"System":"Sol","ShipMarketID":128016640,"Distance":17.4,"TransferPrice":2400000,"TransferTime":3600,"MarketID":128666762}""";

    public const string SellOnRebuy =
        """{"timestamp":"2026-01-01T10:08:00Z","event":"SellShipOnRebuy","ShipType":"asp","System":"Sol","SellShipId":3,"ShipPrice":15000000}""";
}
