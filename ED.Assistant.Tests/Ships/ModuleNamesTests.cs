using ED.Assistant.Domain.Ships;

namespace ED.Assistant.Tests.Ships;

public sealed class ModuleNamesTests
{
    [Theory]
    [InlineData("int_hyperdrive_size5_class5", "Frame Shift Drive", "5A")]
    [InlineData("int_hyperdrive_overcharge_size5_class3", "Frame Shift Drive (SCO)", "5C")]
    [InlineData("int_engine_size3_class5_fast", "Enhanced Performance Thrusters", "3A")]
    [InlineData("int_shieldgenerator_size6_class5_strong", "Prismatic Shield Generator", "6A")]
    [InlineData("int_shieldgenerator_size5_class3_fast", "Bi-Weave Shield Generator", "5C")]
    [InlineData("int_shieldgenerator_size4_class1", "Shield Generator", "4E")]
    [InlineData("int_dronecontrol_prospector_size3_class5", "Prospector Limpet Controller", "3A")]
    [InlineData("int_guardianfsdbooster_size5", "Guardian FSD Booster", "5")]
    [InlineData("int_dockingcomputer_advanced", "Advanced Docking Computer", "")]
    [InlineData("int_detailedsurfacescanner_tiny", "Detailed Surface Scanner", "")]
    [InlineData("hpt_shieldbooster_size0_class5", "Shield Booster", "0A")]
    [InlineData("Int_PowerPlant_Size7_Class5", "Power Plant", "7A")]
    public void Internals_AreNamedAndRated(string item, string name, string rating)
    {
        var module = ModuleNames.Describe(item);

        Assert.Equal(name, module.Name);
        Assert.Equal(rating, module.Rating);
        Assert.Equal("", module.Mount);
    }

    [Theory]
    [InlineData("hpt_pulselaser_gimbal_medium", "Pulse Laser", "Gimballed · Medium")]
    [InlineData("hpt_multicannon_fixed_large", "Multi-Cannon", "Fixed · Large")]
    [InlineData("hpt_beamlaser_turret_huge", "Beam Laser", "Turreted · Huge")]
    [InlineData("hpt_mining_abrblstr_fixed_small", "Abrasion Blaster", "Fixed · Small")]
    [InlineData("hpt_guardian_gausscannon_fixed_medium", "Guardian Gauss Cannon", "Fixed · Medium")]
    // A utility's mount is not a choice
    [InlineData("hpt_heatsinklauncher_turret_tiny", "Heat Sink Launcher", "")]
    [InlineData("hpt_xenoscanner_basic_tiny", "Xeno Scanner", "")]
    public void Weapons_ShowTheirMount(string item, string name, string mount)
    {
        var module = ModuleNames.Describe(item);

        Assert.Equal(name, module.Name);
        Assert.Equal("", module.Rating);
        Assert.Equal(mount, module.Mount);
    }

    [Theory]
    [InlineData("krait_mkii_armour_grade3", "Military Grade Composite")]
    [InlineData("anaconda_armour_mirrored", "Mirrored Surface Composite")]
    [InlineData("python_armour_grade1", "Lightweight Alloy")]
    public void Armour_IsNamedByGrade(string item, string name) => Assert.Equal(name, ModuleNames.Describe(item).Name);

    [Fact]
    public void UnknownModules_AreMadeReadable()
    {
        Assert.Equal("Shiny Thing", ModuleNames.Describe("int_shiny_thing_size2_class1").Name);
        Assert.Equal("2E", ModuleNames.Describe("int_shiny_thing_size2_class1").Rating);
        Assert.Equal("Empty", ModuleNames.Describe(null).Name);
    }

    [Theory]
    [InlineData("Armour", ModuleGroup.Core)]
    [InlineData("FrameShiftDrive", ModuleGroup.Core)]
    [InlineData("Slot03_Size5", ModuleGroup.Optional)]
    [InlineData("Military02", ModuleGroup.Optional)]
    [InlineData("HugeHardpoint1", ModuleGroup.Hardpoints)]
    [InlineData("TinyHardpoint4", ModuleGroup.Utility)]
    public void Slots_FallInTheirGroup(string slot, ModuleGroup group) => Assert.Equal(group, ModuleNames.GroupOf(slot));

    [Theory]
    [InlineData("PaintJob")]
    [InlineData("Decal1")]
    [InlineData("ShipName0")]
    [InlineData("PlanetaryApproachSuite")]
    [InlineData("VesselVoice")]
    [InlineData("")]
    public void CosmeticsAndFixedInternals_AreSkipped(string slot) => Assert.Null(ModuleNames.GroupOf(slot));

    [Theory]
    [InlineData("Slot03_Size5", "Size 5")]
    [InlineData("Military01", "Military")]
    [InlineData("LargeHardpoint2", "Large")]
    [InlineData("TinyHardpoint1", "Utility")]
    [InlineData("PowerPlant", "")]
    public void SlotLabels(string slot, string label) => Assert.Equal(label, ModuleNames.SlotLabel(slot));

    [Fact]
    public void SlotOrder_CoreInOutfittingOrder_HardpointsLargestFirst()
    {
        Assert.True(ModuleNames.SlotOrder("Armour") < ModuleNames.SlotOrder("PowerPlant"));
        Assert.True(ModuleNames.SlotOrder("PowerPlant") < ModuleNames.SlotOrder("FuelTank"));
        Assert.True(ModuleNames.SlotOrder("HugeHardpoint1") < ModuleNames.SlotOrder("LargeHardpoint1"));
        Assert.True(ModuleNames.SlotOrder("LargeHardpoint2") < ModuleNames.SlotOrder("MediumHardpoint1"));
        Assert.True(ModuleNames.SlotOrder("Slot02_Size6") < ModuleNames.SlotOrder("Slot10_Size1"));
        Assert.True(ModuleNames.SlotOrder("Slot10_Size1") < ModuleNames.SlotOrder("Military01"));
    }

    [Theory]
    [InlineData("krait_mkii", null, "Krait Mk II")]
    [InlineData("Federation_Corvette", null, "Federal Corvette")]
    [InlineData("type9_military", null, "Type-10 Defender")]
    [InlineData("asp", "Asp Explorer (localised)", "Asp Explorer (localised)")]
    [InlineData("brand_new_ship", null, "Brand New Ship")]
    [InlineData(null, null, "Unknown ship")]
    public void ShipNames_Display(string? symbol, string? localised, string name) =>
        Assert.Equal(name, ShipNames.Display(symbol, localised));
}
