using System.Xml.Linq;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Odyssey;
using ED.Assistant.Presentation.Helpers.Gear;
using ED.Assistant.Presentation.ViewModels.Gear;
using ED.Assistant.Tests.Inventory;

namespace ED.Assistant.Tests.Odyssey;

/// <summary>Suits and weapons: names, upgrade costs, the gear followed from the journal, the page.</summary>
public sealed class OdysseyGearTests
{
    private const long Maverick = 1700217809818876;
    private const long Rifle = 1700217863661544;
    private const long Pistol = 1700216182854765;
    private const long Sniper = 1700300000000001;
    private const long Dominator = 1700400000000002;

    internal const string Loadout = """
        {"timestamp":"2026-12-05T10:00:00Z","event":"SuitLoadout","SuitID":1700217809818876,"SuitName":"utilitysuit_class2","SuitName_Localised":"Maverick Suit","SuitMods":["suit_backpackcapacity"],"LoadoutID":4293000002,"LoadoutName":"Mining","Modules":[
         {"SlotName":"PrimaryWeapon1","SuitModuleID":1700217863661544,"ModuleName":"wpn_m_assaultrifle_kinetic_fauto","ModuleName_Localised":"Karma AR-50","Class":3,"WeaponMods":["weapon_stability"]},
         {"SlotName":"SecondaryWeapon","SuitModuleID":1700216182854765,"ModuleName":"wpn_s_pistol_plasma_charged","ModuleName_Localised":"Manticore Tormentor","Class":1,"WeaponMods":[]}]}
        """;

    private const string BuySniper = """{"timestamp":"2026-12-05T10:05:00Z","event":"BuyWeapon","Name":"wpn_m_sniper_plasma_charged","Name_Localised":"Manticore Executioner","Price":175000,"SuitModuleID":1700300000000001,"Class":1,"WeaponMods":[]}""";

    private const string EquipSniper = """{"timestamp":"2026-12-05T10:06:00Z","event":"LoadoutEquipModule","LoadoutName":"Mining","SuitID":1700217809818876,"SuitName":"utilitysuit_class2","LoadoutID":4293000002,"SlotName":"PrimaryWeapon2","ModuleName":"wpn_m_sniper_plasma_charged","ModuleName_Localised":"Manticore Executioner","Class":1,"WeaponMods":[],"SuitModuleID":1700300000000001}""";

    private const string UpgradeRifle = """{"timestamp":"2026-12-05T10:07:00Z","event":"UpgradeWeapon","Name":"wpn_m_assaultrifle_kinetic_fauto","Name_Localised":"Karma AR-50","SuitModuleID":1700217863661544,"Class":4,"Cost":500000}""";

    private const string UpgradeSuit = """{"timestamp":"2026-12-05T10:08:00Z","event":"UpgradeSuit","Name":"utilitysuit_class3","Name_Localised":"Maverick Suit","SuitID":1700217809818876,"Class":3,"Cost":1500000}""";

    private const string SellPistol = """{"timestamp":"2026-12-05T10:09:00Z","event":"SellWeapon","Name":"wpn_s_pistol_plasma_charged","Price":50000,"SuitModuleID":1700216182854765}""";

    private const string CreateCombatLoadout = """{"timestamp":"2026-12-05T10:10:00Z","event":"CreateSuitLoadout","SuitID":1700400000000002,"SuitName":"tacticalsuit_class1","SuitName_Localised":"Dominator Suit","SuitMods":[],"LoadoutID":4293000003,"LoadoutName":"Combat","Modules":[]}""";

    private const string RemoveSniper = """{"timestamp":"2026-12-05T10:11:00Z","event":"LoadoutRemoveModule","LoadoutName":"Mining","SuitID":1700217809818876,"SuitName":"utilitysuit_class3","LoadoutID":4293000002,"SlotName":"PrimaryWeapon2","ModuleName":"wpn_m_sniper_plasma_charged","SuitModuleID":1700300000000001}""";

    /// <summary>Exactly what the Karma AR-50's class 4 costs, and a little more of one.</summary>
    internal const string Locker = """
        {"timestamp":"2026-12-05T09:59:00Z","event":"ShipLocker",
         "Items":[{"Name":"weaponschematic","Name_Localised":"Weapon Schematic","OwnerID":0,"Count":8},{"Name":"weaponschematic","OwnerID":12,"MissionID":99,"Count":4},{"Name":"compressionliquefiedgas","OwnerID":0,"Count":10}],
         "Components":[{"Name":"tungstencarbide","OwnerID":0,"Count":25},{"Name":"weaponcomponent","OwnerID":0,"Count":30}],
         "Consumables":[],
         "Data":[{"Name":"manufacturinginstructions","OwnerID":0,"Count":10}]}
        """;

    private const string LockerStub = """{"timestamp":"2026-12-05T10:30:00Z","event":"ShipLocker"}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    // Catalog and names

    [Fact]
    public void UpgradeCost_AddsUpTheClasses()
    {
        var cost = OdysseyCatalog.UpgradeCost(GearKind.Weapon, "Karma AR-50", 3, 5);

        Assert.Equal(new MaterialCount("weaponschematic", 25), cost[0]);
        Assert.Equal(new MaterialCount("tungstencarbide", 60), cost.Single(m => m.Symbol == "tungstencarbide"));
        Assert.Empty(OdysseyCatalog.UpgradeCost(GearKind.Weapon, "Karma AR-50", 5, 5));
        Assert.Empty(OdysseyCatalog.UpgradeCost(GearKind.Weapon, "No such gun", 1, 5));
    }

    [Fact]
    public void Catalog_HasEverySuitAndWeapon_AndNamesItsMaterials()
    {
        foreach (var suit in new[] { "Maverick", "Dominator", "Artemis" })
            Assert.True(OdysseyCatalog.IsUpgradable(GearKind.Suit, suit), suit);
        foreach (var weapon in new[] { "Karma AR-50", "Karma C-44", "Karma P-15", "Karma L-6", "Manticore Oppressor",
                     "Manticore Intimidator", "Manticore Executioner", "Manticore Tormentor", "TK Aphelion", "TK Eclipse", "TK Zenith" })
            Assert.True(OdysseyCatalog.IsUpgradable(GearKind.Weapon, weapon), weapon);

        Assert.Equal("Weapon Schematic", OdysseyCatalog.MaterialName("weaponschematic"));
        Assert.Equal(OdysseySection.Data, OdysseyCatalog.Material("manufacturinginstructions")?.Section);
        Assert.Equal("unknownthing", OdysseyCatalog.MaterialName("unknownthing"));
    }

    [Theory]
    [InlineData("utilitysuit_class3", null, "Maverick", 3)]
    [InlineData("tacticalsuit_class1", "Dominator Suit", "Dominator", 1)]
    [InlineData("explorationsuit_class5", null, "Artemis", 5)]
    [InlineData("flightsuit", "Remlok Flight Suit", "Flight Suit", 1)]
    [InlineData("newsuit_class2", "Shiny Suit", "Shiny", 2)]
    public void SuitNames_AndClasses(string symbol, string? localised, string name, int grade) =>
        Assert.Equal((name, grade), GearNames.Suit(symbol, localised));

    [Fact]
    public void WeaponAndModNames_AreEnglish_WhateverTheGamesLanguage()
    {
        Assert.Equal("Karma AR-50", GearNames.Weapon("wpn_m_assaultrifle_kinetic_fauto", "Карма AR-50"));
        Assert.Equal("Brand new gun", GearNames.Weapon("wpn_new", "Brand new gun"));
        Assert.Equal("Stability", GearNames.Mod("weapon_stability"));
        Assert.Equal("Shinynewthing", GearNames.Mod("suit_shinynewthing"));
        Assert.Equal("Secondary", GearNames.Slot("SecondaryWeapon"));
    }

    // Journal state

    [Fact]
    public async Task Loadout_IsWorn_WithItsSuitAndWeapons()
    {
        var gear = (await ApplyAsync(Loadout)).Gear;

        Assert.Equal(3, gear.Count);
        var loadout = gear.Current!;
        Assert.Equal("Mining", loadout.Name);
        Assert.Equal(Maverick, loadout.SuitId);
        Assert.Equal(Rifle, loadout.Slots["PrimaryWeapon1"]);
        var suit = gear.Find(Maverick)!;
        Assert.Equal(("Maverick", 2), (suit.Name, suit.Class));
        Assert.Equal(new[] { "suit_backpackcapacity" }, suit.Mods);
        Assert.Equal(("Karma AR-50", 3), (gear.Find(Rifle)!.Name, gear.Find(Rifle)!.Class));
    }

    [Fact]
    public async Task Purchases_Upgrades_Sales_AndSlots_AreFollowed()
    {
        var gear = (await ApplyAsync(Loadout, BuySniper, EquipSniper, UpgradeRifle, UpgradeSuit, SellPistol)).Gear;

        Assert.Equal(4, gear.Find(Rifle)!.Class);
        Assert.Equal(new[] { "weapon_stability" }, gear.Find(Rifle)!.Mods); // the upgrade line doesn't repeat them
        Assert.Equal(3, gear.Find(Maverick)!.Class);
        Assert.Equal(new[] { "suit_backpackcapacity" }, gear.Find(Maverick)!.Mods);
        Assert.Null(gear.Find(Pistol));
        Assert.False(gear.Current!.Slots.ContainsKey("SecondaryWeapon")); // sold: no longer worn
        Assert.Equal(Sniper, gear.Current.Slots["PrimaryWeapon2"]);

        var removed = (await ApplyAsync(Loadout, BuySniper, EquipSniper, RemoveSniper)).Gear;
        Assert.False(removed.Current!.Slots.ContainsKey("PrimaryWeapon2"));
        Assert.NotNull(removed.Find(Sniper)); // still owned
    }

    [Fact]
    public async Task NewLoadout_IsNotWorn()
    {
        var gear = (await ApplyAsync(Loadout, CreateCombatLoadout)).Gear;

        Assert.Equal("Mining", gear.Current!.Name);
        Assert.Equal("Dominator", gear.Find(Dominator)!.Name);
    }

    [Fact]
    public async Task ShipLocker_LaterLinesWithoutContents_KeepTheContents()
    {
        var state = await ApplyAsync(Locker, LockerStub);

        Assert.NotNull(state.ShipLocker!.Items);
        Assert.Equal(12, GearDisplay.Locker(state.ShipLocker)!["weaponschematic"]); // stacks added up
    }

    [Fact]
    public async Task Snapshot_SharesTheGear()
    {
        var state = await ApplyAsync(Loadout);

        Assert.Same(state.Gear, state.CreateSnapshot().Gear);
    }

    // The page

    [Fact]
    public async Task Display_SaysWhatEachNextClassNeeds()
    {
        var state = await ApplyAsync(Locker, Loadout);

        var display = GearDisplay.From(state.Gear, GearDisplay.Locker(state.ShipLocker));

        Assert.Equal("Mining", display.LoadoutName);
        Assert.Equal(new[] { "Suit", "Primary 1", "Secondary" }, display.Loadout.Select(l => l.Slot).ToArray());
        Assert.Equal("Extra backpack capacity", display.Loadout[0].Mods);
        Assert.Equal("1", display.Suits);
        Assert.Equal("2", display.Weapons);

        var rifle = display.Rows.Single(r => r.Id == Rifle);
        Assert.True(rifle.IsWorn);
        Assert.Equal("Class 4: ready", rifle.NextUpgrade);
        Assert.True(rifle.IsNextReady);
        var suit = display.Rows.Single(r => r.Id == Maverick);
        // Class 3 needs 6 materials; the locker's 10 Manufacturing Instructions cover the 5 needed
        Assert.Equal("Class 3: 5 of 6 materials short", suit.NextUpgrade);
        Assert.Equal("Suit", display.Rows[0].Kind); // suits first
        Assert.Equal("1 of 3", display.ReadyUpgrades);
    }

    [Fact]
    public async Task Display_WithoutTheLocker_SaysSo()
    {
        var gear = (await ApplyAsync(Loadout)).Gear;

        var display = GearDisplay.From(gear, null);

        Assert.False(display.HasLocker);
        Assert.Equal("Class 4: Ship Locker not read yet", display.Rows.Single(r => r.Id == Rifle).NextUpgrade);
        Assert.Equal("—", display.ReadyUpgrades);
    }

    [Fact]
    public async Task Planner_AddsUpToTheChosenClass()
    {
        var state = await ApplyAsync(Locker, Loadout);
        using var vm = new GearViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        vm.Apply(state.Gear, state.ShipLocker);

        vm.SelectedRow = vm.Display.Rows.Single(r => r.Id == Rifle);

        Assert.Equal(new[] { 4, 5 }, vm.TargetClasses);
        Assert.Equal(4, vm.TargetClass);
        Assert.All(vm.Plan, m => Assert.False(m.IsMissing));
        Assert.Equal("The Ship Locker has everything: upgrade at Pioneer Supplies.", vm.PlanSummary);

        vm.TargetClass = 5;
        var schematics = vm.Plan.Single(m => m.Name == "Weapon Schematic");
        Assert.Equal((25, 12), (schematics.Need, schematics.Have));
        Assert.Equal("12 / 25", schematics.Counts);
        Assert.Equal("Short of 5 of 5 materials.", vm.PlanSummary);
    }

    [Fact]
    public async Task Planner_KeepsTheItem_WhenTheGearChanges()
    {
        var before = await ApplyAsync(Locker, Loadout);
        var after = await ApplyAsync(Locker, Loadout, UpgradeRifle);
        using var vm = new GearViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        vm.Apply(before.Gear, before.ShipLocker);
        vm.SelectedRow = vm.Display.Rows.Single(r => r.Id == Rifle);

        vm.Apply(after.Gear, after.ShipLocker);

        Assert.Equal(Rifle, vm.SelectedRow?.Id);
        Assert.Equal(new[] { 5 }, vm.TargetClasses);
        Assert.Equal(5, vm.TargetClass);
    }

    [Fact]
    public async Task Planner_TopClass_HasNothingToPlan()
    {
        var state = await ApplyAsync(Loadout.Replace("\"Class\":3", "\"Class\":5"));
        using var vm = new GearViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        vm.Apply(state.Gear, null);

        vm.SelectedRow = vm.Display.Rows.Single(r => r.Id == Rifle);

        Assert.Empty(vm.TargetClasses);
        Assert.Empty(vm.Plan);
        Assert.Equal("Top class", vm.PlanSummary);
    }

    [Fact]
    public void View_IsShownForItsViewModel()
    {
        XNamespace avalonia = "https://github.com/avaloniaui";
        var root = FindProjectFolder();
        var view = XDocument.Load(Path.Combine(root, "Presentation/Views/Gear/GearView.axaml")).Root!;
        var app = XDocument.Load(Path.Combine(root, "App/App.axaml")).Root!;

        var table = Assert.Single(view.Descendants(avalonia + "ListBox"));
        Assert.Equal("{Binding Display.Rows}", (string?)table.Attribute("ItemsSource"));
        Assert.Equal("{Binding SelectedRow}", (string?)table.Attribute("SelectedItem"));
        Assert.Contains(view.Descendants(avalonia + "ComboBox"), e => (string?)e.Attribute("SelectedItem") == "{Binding TargetClass}");
        Assert.Single(app.Descendants(avalonia + "DataTemplate"),
            e => ((string?)e.Attribute("DataType"))?.EndsWith(":GearViewModel}") == true);
    }

    private static string FindProjectFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var project = Path.Combine(dir.FullName, "ED.Assistant");
            if (File.Exists(Path.Combine(project, "ED.Assistant.csproj")))
                return project;
        }

        throw new DirectoryNotFoundException("ED.Assistant project folder not found above the test output folder");
    }
}
