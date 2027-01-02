// <copyright file="StarterKitPresets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;

/// <summary>
/// The ready-made starter kits. A preset sets the Zen, the healing and mana potions for everybody, and the item level of
/// the weapons. The easy kit adds a set of armor to it. Everything else of the kit (other items,
/// coins, stat points, the buff, who gets it) stays as the host chose it.
/// </summary>
public static class StarterKitPresets
{
    private const byte PotionGroup = 14;
    private const byte FirstArmorGroup = 7;
    private const byte LastArmorGroup = 11;
    private const byte EasyItemLevel = 3;

    /// <summary>Gets the Zen of a preset.</summary>
    /// <param name="preset">The preset.</param>
    /// <returns>The Zen.</returns>
    public static int ZenOf(StarterKitPreset preset) => preset switch
    {
        StarterKitPreset.Easy => 300_000,
        StarterKitPreset.Medium => new StarterKitConfiguration().Zen,
        StarterKitPreset.Hard => 10_000,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
    };

    /// <summary>Works out what the preset makes of the items of a kit; the given items aren't changed.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="current">The items the kit has.</param>
    /// <param name="preset">The preset.</param>
    /// <returns>The plan.</returns>
    public static StarterKitPresetPlan Plan(GameConfiguration configuration, IEnumerable<StarterKitItem> current, StarterKitPreset preset)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(current);
        var zen = ZenOf(preset);
        var before = current.ToList();
        var easyArmor = ArmorForAllClasses(configuration);
        var removed = new List<StarterKitItem>();
        var added = new List<StarterKitItem>();
        var levels = new List<(StarterKitItem Item, byte Before)>();
        var items = new List<StarterKitItem>();

        var potions = PotionsOf(preset);
        foreach (var row in before)
        {
            if (IsPotionForEverybody(row))
            {
                if (potions.FirstOrDefault(p => IsSame(p, row)) is { } same)
                {
                    potions.Remove(same);
                    items.Add(Copy(row));
                }
                else
                {
                    removed.Add(row);
                }
            }
            else if (preset != StarterKitPreset.Easy && easyArmor.Any(a => a.Rows.Any(r => IsSame(r, row))))
            {
                removed.Add(row);
            }
            else
            {
                var kept = Copy(row);
                items.Add(kept);
                if (BestLevel(configuration, kept, preset == StarterKitPreset.Easy ? EasyItemLevel : (byte)0) is { } level && level != kept.Level)
                {
                    levels.Add((kept, kept.Level));
                    kept.Level = level;
                }
            }
        }

        added.AddRange(potions);
        items.AddRange(potions);

        var weapons = StarterKitWeapons.AddForAllClasses(configuration, items, preset == StarterKitPreset.Easy ? EasyItemLevel : (byte)0);
        added.AddRange(weapons.Added);
        var points = new Dictionary<int, int>();
        if (preset == StarterKitPreset.Easy)
        {
            // A class whose armor the host chose keeps that one.
            foreach (var (rows, classNumber, needed) in easyArmor)
            {
                if (!items.Any(i => i.Count > 0 && i.Group is >= FirstArmorGroup and <= LastArmorGroup && (i.ClassNumber < 0 || i.ClassNumber == classNumber)))
                {
                    added.AddRange(rows);
                    items.AddRange(rows);
                    points[classNumber] = needed;
                }
            }
        }

        return new(preset, zen, items, added, removed, levels, weapons.Unresolved, points);
    }

    /// <summary>
    /// Gets the armor of one set for each class: of the sets with the most pieces for the class the one which a new
    /// character needs the fewest stat points for. On the real data no class can wear ordinary armor at once, so the rows
    /// are +0 (a higher level needs more points) and marked with <see cref="StarterKitItem.StatsFirst"/>. Armor which
    /// can't be upgraded at all (the lucky sets) isn't given.
    /// </summary>
    private static List<(List<StarterKitItem> Rows, int ClassNumber, int Points)> ArmorForAllClasses(GameConfiguration configuration)
    {
        var result = new List<(List<StarterKitItem> Rows, int ClassNumber, int Points)>();
        foreach (var characterClass in configuration.CharacterClasses.Where(c => c.CanGetCreated).OrderBy(c => c.Number))
        {
            using var attributes = StarterKitWeapons.CreateNewCharacterAttributes(configuration, characterClass);
            var best = configuration.Items
                .Where(i => i is { IsActive: true, MaximumItemLevel: > 0, ItemSlot: not null, Group: >= FirstArmorGroup and <= LastArmorGroup } && i.QualifiedCharacters.Contains(characterClass))
                .Select(i => (Definition: i, Unmet: PlayerItemExtensions.UnmetRequirements(attributes, new TemporaryItem { Definition = i, Durability = 1 }, configuration)))
                .GroupBy(p => p.Definition.Number)
                .Where(set => !set.Any(p => p.Unmet.Any(r => r.Attr == Stats.Level)))
                .Select(set => (
                    Pieces: set.Select(p => p.Definition).OrderBy(d => d.Group).ToList(),
                    Points: set.SelectMany(p => p.Unmet).GroupBy(r => r.Attr).Sum(stat => stat.Max(r => r.Value) - (int)attributes[stat.Key])))
                .OrderByDescending(set => set.Pieces.Count)
                .ThenBy(set => set.Points)
                .ThenBy(set => set.Pieces[0].Number)
                .FirstOrDefault();
            if (best.Pieces is not null)
            {
                result.Add((best.Pieces.Select(d => new StarterKitItem { Group = d.Group, Number = d.Number, ClassNumber = characterClass.Number, StatsFirst = best.Points > 0 }).ToList(), characterClass.Number, best.Points));
            }
        }

        return result;
    }

    /// <summary>
    /// Gets the highest level up to the wanted one at which every class which gets the row can wear it; <c>null</c> when
    /// the row isn't a weapon or armor, or can't be worn at once at any of these levels (it stays as the host made it).
    /// </summary>
    private static byte? BestLevel(GameConfiguration configuration, StarterKitItem row, byte wanted)
    {
        if (row.StatsFirst
            || !(StarterKitWeapons.IsWeaponRow(configuration, row) || row.Group is >= FirstArmorGroup and <= LastArmorGroup)
            || configuration.Items.FirstOrDefault(i => i.Group == row.Group && i.Number == row.Number) is not { IsActive: true, ItemSlot: not null } definition)
        {
            return null;
        }

        var classes = configuration.CharacterClasses
            .Where(c => c.CanGetCreated && (row.ClassNumber == c.Number || (row.ClassNumber < 0 && definition.QualifiedCharacters.Contains(c))))
            .ToList();
        for (var level = (int)wanted; classes.Count > 0 && level >= 0; level--)
        {
            var specification = new ItemSpecification((byte)row.Group, row.Number, (byte)level, row.Skill, row.Luck, row.OptionLevel, row.ExcellentOptions);
            if (classes.All(characterClass =>
                {
                    using var attributes = StarterKitWeapons.CreateNewCharacterAttributes(configuration, characterClass);
                    return StarterKitWeapons.CheckEquipment(configuration, characterClass, definition, specification, attributes) == StarterWeaponProblem.None;
                }))
            {
                return (byte)level;
            }
        }

        return null;
    }

    private static List<StarterKitItem> PotionsOf(StarterKitPreset preset) => preset switch
    {
        StarterKitPreset.Easy => [Potion(2, 6), Potion(5, 4)],
        StarterKitPreset.Medium => StarterKitConfiguration.CreateDefaultItems().Where(IsPotionForEverybody).ToList(),
        StarterKitPreset.Hard => [Potion(1, 1), Potion(4, 1)],
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
    };

    private static StarterKitItem Potion(short number, int stacks) => new() { Group = PotionGroup, Number = number, Count = stacks, Durability = 3 };

    /// <summary>Healing (1-3) and mana potions (4-6) which every class gets.</summary>
    private static bool IsPotionForEverybody(StarterKitItem row) => row is { Group: PotionGroup, Number: >= 1 and <= 6, ClassNumber: < 0 };

    private static StarterKitItem Copy(StarterKitItem i) => new()
    {
        Group = i.Group, Number = i.Number, Level = i.Level, Count = i.Count, Durability = i.Durability, Skill = i.Skill,
        Luck = i.Luck, OptionLevel = i.OptionLevel, ExcellentOptions = i.ExcellentOptions, ClassNumber = i.ClassNumber, StatsFirst = i.StatsFirst,
    };

    private static bool IsSame(StarterKitItem a, StarterKitItem b) =>
        a.Group == b.Group && a.Number == b.Number && a.ClassNumber == b.ClassNumber && a.Level == b.Level && a.Count == b.Count
        && a.Durability == b.Durability && a.Skill == b.Skill && a.Luck == b.Luck && a.OptionLevel == b.OptionLevel && a.ExcellentOptions == b.ExcellentOptions && a.StatsFirst == b.StatsFirst;
}
