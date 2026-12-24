// <copyright file="BotStarterGear.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;

/// <summary>Selects the first items of a new bot.</summary>
/// <remarks>
/// Unconfirmed: a bot gets for each slot the item with the highest drop level which isn't above its own level, which monsters drop, and
/// for which up to half of its points are enough. The weapon comes first, then the armor.
/// </remarks>
public sealed class BotStarterGear
{
    private const byte BowGroup = 4;
    private const short BoltNumber = 7;
    private const short ArrowNumber = 15;

    private readonly GameConfiguration _configuration;
    private readonly IItemStatSettings _settings;
    private readonly CharacterClass _class;
    private readonly int _level;
    private readonly int _budget;
    private readonly Dictionary<AttributeDefinition, int> _minimums = [];

    /// <summary>Initializes a new instance of the <see cref="BotStarterGear"/> class.</summary>
    /// <param name="configuration">The configuration of the game.</param>
    /// <param name="settings">The values of the items.</param>
    /// <param name="characterClass">The class of the bot.</param>
    /// <param name="level">Its level.</param>
    /// <param name="points">All points which it can spend.</param>
    public BotStarterGear(GameConfiguration configuration, IItemStatSettings settings, CharacterClass characterClass, int level, int points)
    {
        (this._configuration, this._settings, this._class, this._level, this._budget) = (configuration, settings, characterClass, level, points / 2);
    }

    /// <summary>Gets the points which the selected items need, by the stats which get them.</summary>
    public IReadOnlyDictionary<AttributeDefinition, int> Minimums => this._minimums;

    /// <summary>Selects the items.</summary>
    /// <param name="build">What the bot becomes.</param>
    /// <param name="itemLevel">The level of the items. An item which can't have it gets its highest one.</param>
    /// <param name="withArmor">Whether it gets armor, too.</param>
    /// <returns>The items, with their slots.</returns>
    public IReadOnlyList<Item> Select(BotBuild build, byte itemLevel, bool withArmor)
    {
        var result = new List<Item>();
        if (this.SelectWeapon(build, itemLevel) is { } weapon)
        {
            result.Add(weapon);
            if (weapon.Definition!.Group == BowGroup)
            {
                var (hand, number) = weapon.ItemSlot == EquipmentSlots.LeftHandSlot ? (EquipmentSlots.RightHandSlot, BoltNumber) : (EquipmentSlots.LeftHandSlot, ArrowNumber);
                if (this._configuration.Items.FirstOrDefault(x => x is { Group: BowGroup, IsAmmunition: true } && x.Number == number) is { } ammunition)
                {
                    result.Add(new TemporaryItem { Definition = ammunition, ItemSlot = hand, Durability = ammunition.Durability });
                }
            }
        }

        if (withArmor)
        {
            foreach (var slot in new[] { EquipmentSlots.ArmorSlot, EquipmentSlots.PantsSlot, EquipmentSlots.HelmSlot, EquipmentSlots.GlovesSlot, EquipmentSlots.BootsSlot })
            {
                if (this.SelectBest(this.GetCandidates(slot), _ => slot, itemLevel) is { } armor)
                {
                    result.Add(armor);
                }
            }
        }

        return result;
    }

    /// <summary>Gets the groups of the weapons which fit the way of a bot.</summary>
    internal static byte[] GetWeaponGroups(BotBuild build) => build.Weights.Count == 0 ? [] : (build.Weights[0].Stat, build.IsElf) switch
    {
        (_, true) => [BowGroup],
        var (stat, _) when stat == Stats.BaseEnergy => [5],
        _ => [0, 1, 2, 3],
    };

    internal static byte GetHand(ItemDefinition definition)
    {
        var slots = definition.ItemSlot!.ItemSlots;
        var isRight = definition.Group == BowGroup ? slots.Contains(EquipmentSlots.RightHandSlot) : !slots.Contains(EquipmentSlots.LeftHandSlot);
        return isRight ? EquipmentSlots.RightHandSlot : EquipmentSlots.LeftHandSlot;
    }

    private Item? SelectWeapon(BotBuild build, byte itemLevel)
    {
        var groups = GetWeaponGroups(build);
        var weapons = this.GetCandidates(EquipmentSlots.LeftHandSlot).Union(this.GetCandidates(EquipmentSlots.RightHandSlot)).Where(x => x.IsWeapon()).ToList();
        return this.SelectBest(weapons.Where(x => groups.Contains(x.Group)), GetHand, itemLevel) ?? this.SelectBest(weapons, GetHand, itemLevel);
    }

    private IEnumerable<ItemDefinition> GetCandidates(byte slot)
        => this._configuration.Items.Where(x => x is { IsActive: true, DropsFromMonsters: true, IsAmmunition: false, IsQuestItem: false }
            && x.DropLevel <= this._level
            && x.ItemSlot?.ItemSlots.Contains(slot) is true
            && x.QualifiedCharacters.Contains(this._class));

    private Item? SelectBest(IEnumerable<ItemDefinition> candidates, Func<ItemDefinition, byte> getSlot, byte itemLevel)
    {
        foreach (var definition in candidates.OrderByDescending(x => x.DropLevel).ThenBy(x => x.Group).ThenBy(x => x.Number))
        {
            var item = new TemporaryItem { Definition = definition, ItemSlot = getSlot(definition), Level = Math.Min(itemLevel, definition.MaximumItemLevel) };
            if (this.TryAfford(item))
            {
                item.Durability = ItemDurability.GetMaximumOfOnePiece(new ItemFacts(item, this._settings));
                return item;
            }
        }

        return null;
    }

    /// <summary>Notes what an item needs, if the points are enough for it and for the items before.</summary>
    private bool TryAfford(Item item)
    {
        var facts = new ItemFacts(item, this._settings);
        var profile = this._settings.Get(item.Definition!).Requirements;
        var minimums = new Dictionary<AttributeDefinition, int>(this._minimums);
        foreach (var requirement in facts.Requirements)
        {
            var value = ItemRequirements.GetValue(facts, requirement, profile);
            if (requirement.Kind == ItemRequirementKind.Level)
            {
                if (value > this._level)
                {
                    return false;
                }

                continue;
            }

            if (GetStat(requirement.Kind) is not { } stat || this._class.GetStatAttribute(stat) is not { } known)
            {
                if (value > 0)
                {
                    return false;
                }

                continue;
            }

            if (value - (int)known.BaseValue is > 0 and var missing)
            {
                minimums[stat] = Math.Max(minimums.GetValueOrDefault(stat), missing);
            }
        }

        if (minimums.Values.Sum(x => (long)x) > this._budget)
        {
            return false;
        }

        foreach (var (stat, value) in minimums)
        {
            this._minimums[stat] = value;
        }

        return true;

        static AttributeDefinition? GetStat(ItemRequirementKind kind) => kind switch
        {
            ItemRequirementKind.Strength => Stats.BaseStrength,
            ItemRequirementKind.Agility => Stats.BaseAgility,
            ItemRequirementKind.Vitality => Stats.BaseVitality,
            ItemRequirementKind.Energy => Stats.BaseEnergy,
            ItemRequirementKind.Leadership => Stats.BaseLeadership,
            _ => null,
        };
    }
}
