// <copyright file="HolidayBoxContentsSeeder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Seeds default contents for empty holiday boxes, fireworks, lucky pouches, GM Gift, and Season 9 boxes (as-110).
/// Never overwrites a box that already has host-configured drops.
/// </summary>
internal static class HolidayBoxContentsSeeder
{
    private static readonly string[] GmGroup4Names =
    [
        "Ring of Ice", "Ring of Poison", "Pendant of Lighting",
    ];

    private static readonly string[] GmGroup3Names =
    [
        "Legendary Staff", "Bluewing Crossbow", "Crystal Sword", "Crystal Morning Star",
        "Bill of Balrog", "Lighting Sword", "Battle Scepter",
        "Dragon Helm", "Dragon Armor", "Dragon Pants", "Dragon Gloves", "Dragon Boots",
        "Guardian Helm", "Guardian Armor", "Guardian Pants", "Guardian Gloves", "Guardian Boots",
        "Legendary Helm", "Legendary Armor", "Legendary Pants", "Legendary Gloves", "Legendary Boots",
        "Adamantine Mask", "Adamantine Armor", "Adamantine Pants", "Adamantine Gloves", "Adamantine Boots",
    ];

    private static readonly string[] GmGroup2NonExcNames =
    [
        "Imp", "Jewel of Bless", "Jewel of Creation", "Jewel of Life", "Wizard's Ring",
    ];

    private static readonly string[] GmGroup2ExcNames =
    [
        "Serpent Spear", "Silver Bow", "Gorgon Staff",
        "Plate Helm", "Plate Armor", "Plate Pants", "Plate Gloves", "Plate Boots",
        "Spirit Helm", "Spirit Armor", "Spirit Pants", "Spirit Gloves", "Spirit Boots",
        "Light Plate Mask", "Light Plate Armor", "Light Plate Pants", "Light Plate Gloves", "Light Plate Boots",
    ];

    private static readonly string[] DevilsBoxGearNames =
    [
        "Lazy Wind Shield", "Lazy Wind Helm", "Lazy Wind Armor", "Lazy Wind Pants", "Lazy Wind Gloves", "Lazy Wind Boots",
        "Stormwing Helm", "Stormwing Armor", "Stormwing Pants", "Stormwing Gloves", "Stormwing Boots",
        "Sticky Helm", "Sticky Armor", "Sticky Pants", "Sticky Gloves", "Sticky Boots",
        "Light Lord Shield", "Light Lord Helmet", "Light Lord Armor", "Light Lord Pants", "Light Lord Gloves", "Light Lord Boots",
        "Dark Devil Shield", "Dark Devil Helm", "Dark Devil Armor", "Dark Devil Pants", "Dark Devil Gloves", "Dark Devil Boots",
        "Ambition Shield", "Ambition Mask", "Ambition Armor", "Ambition Pants", "Ambition Gloves", "Ambition Boots",
        "Hell Night Armor", "Hell Night Pants", "Hell Night Gloves", "Hell Night Boots",
        "Magic Knight Shield", "Magic Knight Armor", "Magic Knight Pants", "Magic Knight Gloves", "Magic Knight Boots",
    ];

    public static void Seed(IContext context, GameConfiguration config, bool isClassic, bool ensurePlugIn = false)
    {
        SeedFireworkBox(context, config, 14, 63, includeCreation: false, ItemDropEffect.Fireworks);

        if (!isClassic)
        {
            SeedFireworkBox(context, config, 14, 51, includeCreation: false, ItemDropEffect.Fireworks);
            SeedFireworkBox(context, config, 14, 99, includeCreation: true, ItemDropEffect.ChristmasFireworks);
            SeedGmGift(context, config);
            SeedLuckyPouchBlue(context, config);
            SeedLuckyPouchRed(context, config);
            SeedSeasonNineBoxes(context, config);
        }

        SeedOliveOfLove(context, config);
        if (ensurePlugIn)
        {
            EnsurePlugInConfiguration(context, config);
        }
    }

    private static void EnsurePlugInConfiguration(IContext context, GameConfiguration config)
    {
        var typeId = new Guid("B5D19C4A-8E12-4F6B-9A31-7D2E4C8B1100");
        if (config.PlugInConfigurations.Any(p => p.TypeId == typeId))
        {
            return;
        }

        var cfg = context.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
        cfg.TypeId = typeId;
        cfg.IsActive = true;
        config.PlugInConfigurations.Add(cfg);
    }

    public static void RestrictClassic(IContext context, GameConfiguration config)
    {
        if (FindBox(config, 14, 11) is { } boxOfLuck)
        {
            foreach (var group in boxOfLuck.DropItems.Where(d => d.SourceItemLevel is 14 or 15).ToList())
            {
                boxOfLuck.DropItems.Remove(group);
                _ = context.DeleteAsync(group);
            }
        }

        foreach (var num in new short[] { 51, 52, 99 })
        {
            if (FindBox(config, 14, num) is { } box)
            {
                foreach (var group in box.DropItems.ToList())
                {
                    box.DropItems.Remove(group);
                    _ = context.DeleteAsync(group);
                }
            }
        }
    }

    private static ItemDefinition? FindBox(GameConfiguration config, byte group, short number) =>
        config.Items.FirstOrDefault(i => i.Group == group && i.Number == number);

    private static ItemDefinition? FindByName(GameConfiguration config, string neutralName) =>
        config.Items.FirstOrDefault(i => string.Equals(i.Name.ValueInNeutralLanguage, neutralName, StringComparison.OrdinalIgnoreCase));

    private static void AddItems(ItemDropItemGroup target, GameConfiguration config, IEnumerable<string> neutralNames)
    {
        foreach (var name in neutralNames)
        {
            if (FindByName(config, name) is { } item && !target.PossibleItems.Contains(item))
            {
                target.PossibleItems.Add(item);
            }
        }
    }

    private static void AddByIds(ItemDropItemGroup target, GameConfiguration config, params (byte Group, short Number)[] ids)
    {
        foreach (var (g, n) in ids)
        {
            if (FindBox(config, g, n) is { } item && !target.PossibleItems.Contains(item))
            {
                target.PossibleItems.Add(item);
            }
        }
    }

    private static ItemDropItemGroup NewGroup(IContext context, ItemDefinition box, byte sourceLevel, SpecialItemType type, double chance, LocalizedString desc, ItemDropEffect effect = ItemDropEffect.Undefined)
    {
        var g = context.CreateNew<ItemDropItemGroup>();
        g.SourceItemLevel = sourceLevel;
        g.ItemType = type;
        g.Chance = chance;
        g.Description = desc;
        g.DropEffect = effect;
        box.DropItems.Add(g);
        return g;
    }

    private static void AddMoney(IContext context, ItemDefinition box, byte sourceLevel, double chance, int amount, LocalizedString desc, ItemDropEffect effect = ItemDropEffect.Undefined)
    {
        var g = NewGroup(context, box, sourceLevel, SpecialItemType.Money, chance, desc, effect);
        g.MoneyAmount = amount;
    }

    private static void SeedFireworkBox(IContext context, GameConfiguration config, byte group, short number, bool includeCreation, ItemDropEffect effect)
    {
        if (FindBox(config, group, number) is not { } box)
        {
            return;
        }

        // Only replace the placeholder effect-only group; leave host-customized boxes alone.
        var existing = box.DropItems.Where(d => d.SourceItemLevel == 0).ToList();
        if (existing.Count > 1 || (existing.Count == 1 && existing[0].ItemType != SpecialItemType.None))
        {
            return;
        }

        foreach (var placeholder in existing)
        {
            box.DropItems.Remove(placeholder);
            _ = context.DeleteAsync(placeholder);
        }

        var jewels = NewGroup(context, box, 0, SpecialItemType.RandomItem, 0.05, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels), effect);
        AddByIds(jewels, config, (12, 15), (14, 13), (14, 14)); // Chaos, Bless, Soul
        if (includeCreation)
        {
            AddByIds(jewels, config, (14, 22)); // Creation
        }

        // 5,000 to 50,000 zen fallback (95% split evenly across 4 tiers)
        AddMoney(context, box, 0, 0.2375, 5_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney), effect);
        AddMoney(context, box, 0, 0.2375, 20_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney), effect);
        AddMoney(context, box, 0, 0.2375, 35_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney), effect);
        AddMoney(context, box, 0, 0.2375, 50_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney), effect);
    }

    private static void SeedGmGift(IContext context, GameConfiguration config)
    {
        if (FindBox(config, 14, 52) is not { } box || box.DropItems.Any(d => d.SourceItemLevel == 0))
        {
            return;
        }

        var g4 = NewGroup(context, box, 0, SpecialItemType.Excellent, 0.01, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxExcellentJewelry));
        AddItems(g4, config, GmGroup4Names);

        var g3 = NewGroup(context, box, 0, SpecialItemType.Excellent, 0.02, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxExcellentHighGear));
        AddItems(g3, config, GmGroup3Names);

        var g2NonExc = NewGroup(context, box, 0, SpecialItemType.RandomItem, 0.011, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewelsAndRings));
        AddItems(g2NonExc, config, GmGroup2NonExcNames);

        var g2Exc = NewGroup(context, box, 0, SpecialItemType.Excellent, 0.039, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxExcellentGear));
        AddItems(g2Exc, config, GmGroup2ExcNames);

        var g1 = NewGroup(context, box, 0, SpecialItemType.RandomItem, 0.10, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
        AddByIds(g1, config, (12, 15), (14, 14));

        AddMoney(context, box, 0, 0.82, 5_000_000, LocalizedString.FromResource(() => ItemDropDescriptions.GMGiftMoney));
    }

    private static void SeedOliveOfLove(IContext context, GameConfiguration config)
    {
        if (FindBox(config, 14, 11) is not { } box || box.DropItems.Any(d => d.SourceItemLevel == 4))
        {
            return;
        }

        var jewels = NewGroup(context, box, 4, SpecialItemType.RandomItem, 0.125, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
        AddByIds(jewels, config, (12, 15), (14, 13), (14, 14), (14, 16), (14, 22));

        var gear = NewGroup(context, box, 4, SpecialItemType.RandomItem, 0.175, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxGear));
        gear.MinimumLevel = 7;
        gear.MaximumLevel = 9;
        AddItems(gear, config, GmGroup3Names);

        AddMoney(context, box, 4, 0.70, 10_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney));
    }

    private static void SeedLuckyPouchBlue(IContext context, GameConfiguration config)
    {
        if (FindBox(config, 14, 11) is not { } box || box.DropItems.Any(d => d.SourceItemLevel == 14))
        {
            return;
        }

        var jewels = NewGroup(context, box, 14, SpecialItemType.RandomItem, 0.075, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
        AddByIds(jewels, config, (12, 15), (14, 13), (14, 14), (14, 16), (14, 22), (14, 42));

        var gear = NewGroup(context, box, 14, SpecialItemType.Excellent, 0.05, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxExcellentGear));
        AddItems(gear, config, GmGroup2ExcNames);

        AddMoney(context, box, 14, 0.875, 100_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney));
    }

    private static void SeedLuckyPouchRed(IContext context, GameConfiguration config)
    {
        if (FindBox(config, 14, 11) is not { } box || box.DropItems.Any(d => d.SourceItemLevel == 15))
        {
            return;
        }

        var jewels = NewGroup(context, box, 15, SpecialItemType.RandomItem, 0.10, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
        AddByIds(jewels, config, (12, 15), (14, 13), (14, 14), (14, 16), (14, 22), (14, 42));

        var gear = NewGroup(context, box, 15, SpecialItemType.Excellent, 0.075, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxExcellentHighGear));
        AddItems(gear, config, GmGroup3Names);

        AddMoney(context, box, 15, 0.825, 250_000, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxMoney));
    }

    /// <summary>Fills the boxes which only Season 9 has. A box which has contents, or which does not exist yet, is left alone.</summary>
    /// <param name="context">The context.</param>
    /// <param name="config">The game configuration.</param>
    internal static void SeedSeasonNineBoxes(IContext context, GameConfiguration config)
    {
        // 14,254, 14,256, 14,257, 14,258: Jewel of Soul; Scroll of Inferno; Scroll of Decay
        foreach (var num in new short[] { 254, 256, 257, 258 })
        {
            if (FindBox(config, 14, num) is { } box && !box.DropItems.Any())
            {
                var g = NewGroup(context, box, 0, SpecialItemType.RandomItem, 1.0, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewelsAndScrolls));
                AddItems(g, config, ["Jewel of Soul", "Scroll of Inferno", "Scroll of Decay"]);
            }
        }

        // 14,259 Devil's Box
        if (FindBox(config, 14, 259) is { } devilsBox && !devilsBox.DropItems.Any())
        {
            var weapons = NewGroup(context, devilsBox, 0, SpecialItemType.RandomItem, 0.05, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxWeapons));
            AddItems(weapons, config, ["Miracle Staff", "Summon Spirit Stick"]);

            var gear = NewGroup(context, devilsBox, 0, SpecialItemType.RandomItem, 0.10, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxGear));
            AddItems(gear, config, DevilsBoxGearNames);

            var jewels = NewGroup(context, devilsBox, 0, SpecialItemType.RandomItem, 0.85, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
            AddByIds(jewels, config, (14, 14), (14, 13), (14, 16));
        }

        // 14,260 High Devil's Box
        if (FindBox(config, 14, 260) is { } highDevilsBox && !highDevilsBox.DropItems.Any())
        {
            var weapons = NewGroup(context, highDevilsBox, 0, SpecialItemType.RandomItem, 0.20, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxWeapons));
            AddItems(weapons, config, ["Miracle Staff", "Summon Spirit Stick"]);

            var gear = NewGroup(context, highDevilsBox, 0, SpecialItemType.RandomItem, 0.40, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxGear));
            AddItems(gear, config, DevilsBoxGearNames);

            var jewels = NewGroup(context, highDevilsBox, 0, SpecialItemType.RandomItem, 0.40, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxJewels));
            AddByIds(jewels, config, (14, 14), (14, 13), (14, 16));
        }

        // 14,261 Guardsman's Box (14,224 not in repo -> omitted)
        if (FindBox(config, 14, 261) is { } guardsBox && !guardsBox.DropItems.Any())
        {
            var mid = NewGroup(context, guardsBox, 0, SpecialItemType.RandomItem, 0.45, LocalizedString.FromResource(() => SeasonNineItemNames.BlessOfLightMiddleGrade));
            AddItems(mid, config, ["Bless of Light (Middle Grade)"]);

            var low = NewGroup(context, guardsBox, 0, SpecialItemType.RandomItem, 0.55, LocalizedString.FromResource(() => SeasonNineItemNames.BlessOfLightLowGrade));
            AddItems(low, config, ["Bless of Light (Low Grade)"]);
        }

        // 14,262 Guardman Captain's Box (14,224 not in repo -> omitted)
        if (FindBox(config, 14, 262) is { } capBox && !capBox.DropItems.Any())
        {
            var mid = NewGroup(context, capBox, 0, SpecialItemType.RandomItem, 0.45, LocalizedString.FromResource(() => SeasonNineItemNames.BlessOfLightMiddleGrade));
            AddItems(mid, config, ["Bless of Light (Middle Grade)"]);

            var packed = NewGroup(context, capBox, 0, SpecialItemType.RandomItem, 0.55, LocalizedString.FromResource(() => ItemDropDescriptions.GiftBoxPackedJewels));
            packed.MinimumLevel = 0;
            packed.MaximumLevel = 2;
            AddItems(packed, config, ["Packed Jewel of Bless", "Packed Jewel of Soul", "Packed Jewel of Life", "Packed Jewel of Creation"]);
        }
    }
}
