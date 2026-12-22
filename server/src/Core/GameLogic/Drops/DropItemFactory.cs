// <copyright file="DropItemFactory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Creates the item of a selected drop group.
/// </summary>
internal sealed class DropItemFactory
{
    private const int MaximumLevelGap = 12;
    private const int MonsterLevelsPerItemLevel = 3;
    private const int SkillPercent = 50;

    private readonly DropConfiguration _configuration;
    private readonly bool _isClassic;
    private readonly int _maximumOptionLevel;

    /// <summary>
    /// Initializes a new instance of the <see cref="DropItemFactory"/> class.
    /// </summary>
    /// <param name="configuration">The settings.</param>
    public DropItemFactory(DropConfiguration configuration)
    {
        this._configuration = configuration;
        this._isClassic = configuration.Realm == RealmKind.Classic;
        this._maximumOptionLevel = configuration.MaximumItemOptionLevelDrop is >= 1 and <= 4 and var level ? level : 3;
    }

    /// <summary>Creates an item.</summary>
    /// <param name="group">The drop group.</param>
    /// <param name="ownItems">The fitting items of the group's own list; empty if it has no own list.</param>
    /// <param name="monsterLevel">The level of the monster; <c>null</c> for boxes and events.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The item, or <c>null</c> when no item fits.</returns>
    public GeneratedItem? Create(DropItemGroup group, IReadOnlyList<DropItemDefinition> ownItems, int? monsterLevel, IRandomizer random)
    {
        if (this._isClassic && group.ItemType is SpecialItemType.Ancient or SpecialItemType.SocketItem)
        {
            return null;
        }

        var hasOwnItems = ownItems.Count > 0;
        var candidates = (hasOwnItems ? ownItems : this.FindGeneralItems(group.ItemType, monsterLevel))
            .Where(definition => definition.IsActive && !(this._isClassic && definition.IsMuunOrPentagram))
            .ToList();
        if (candidates.SelectRandom(random) is not { } selected)
        {
            return null;
        }

        var item = new GeneratedItem(selected);
        if (!hasOwnItems && monsterLevel is { } level && group.ItemType is SpecialItemType.RandomItem or SpecialItemType.SocketItem)
        {
            item.Level = Math.Min((level - selected.DropLevel) / MonsterLevelsPerItemLevel, selected.MaximumItemLevel);
        }

        this.AddOptions(item, group, random);

        // A level which is set afterwards doesn't raise the durability.
        item.Durability = ItemDurability.GetMaximumOfOnePiece(item);
        if (hasOwnItems || monsterLevel is null)
        {
            var groupLevel = group is BoxDropItemGroup box ? random.NextInt(box.MinimumLevel, box.MaximumLevel + 1) : group.ItemLevel ?? 0;
            item.Level = Math.Min(groupLevel, selected.MaximumItemLevel);
        }

        return item;
    }

    private static void AddExcellentOptions(GeneratedItem item, DropItemGroup group, IRandomizer random)
    {
        if (item.Definition.OptionPools.FirstOrDefault(pool => pool.Contains(ItemOptionKind.Excellent)) is not { } excellent)
        {
            return;
        }

        var maximum = group.MaximumExcellentOptions ?? excellent.MaximumOptionsPerItem;
        var chance = group.ExcellentOptionChance ?? excellent.AddChance;
        var remaining = excellent.Options.ToList();
        for (var i = 0; i < maximum && remaining.Count > 0; i++)
        {
            if (i == 0 || random.NextRandomBool(chance))
            {
                item.Add(TakeRandom(remaining, random)!, 0);
            }
        }
    }

    private static void AddAncientSet(GeneratedItem item, IRandomizer random)
    {
        item.AncientSet = item.Definition.Sets.Where(set => set.IsAncient).ToList().SelectRandom(random);
        if (item.AncientSet?.BonusOption is { } bonus)
        {
            item.Add(bonus, bonus.Levels.SelectRandom(random));
        }
    }

    private static DropOption? TakeRandom(List<DropOption> remaining, IRandomizer random)
    {
        var option = remaining.SelectRandom(random);
        if (option is not null)
        {
            remaining.Remove(option);
        }

        return option;
    }

    private IEnumerable<DropItemDefinition> FindGeneralItems(SpecialItemType type, int? monsterLevel)
    {
        var items = this._configuration.Items.Where(definition => definition.DropsFromMonsters);
        if (type == SpecialItemType.Ancient)
        {
            return items.Where(definition => definition.Sets.Any(set => set.IsAncient));
        }

        if (monsterLevel is not { } level || type is not (SpecialItemType.RandomItem or SpecialItemType.Excellent or SpecialItemType.SocketItem))
        {
            return [];
        }

        if (type == SpecialItemType.Excellent)
        {
            level -= this._configuration.ExcellentItemDropLevelDelta;
        }

        return items.Where(definition => definition.CanDropAtMonsterLevel(level)
            && level - definition.DropLevel <= MaximumLevelGap
            && (definition.MaximumSockets > 0) == (type == SpecialItemType.SocketItem));
    }

    private void AddOptions(GeneratedItem item, DropItemGroup group, IRandomizer random)
    {
        this.AddRandomOptions(item, random);
        if (item.Definition.MaximumSockets > 0 && group.ItemType != SpecialItemType.Excellent && !this._isClassic)
        {
            item.SocketCount = random.NextInt(1, item.Definition.MaximumSockets + 1);
        }

        item.HasSkill = item.Definition.CanHaveSkill && random.NextRandomBool(SkillPercent);
        if (group.ItemType == SpecialItemType.Excellent)
        {
            item.HasSkill = item.Definition.CanHaveSkill;
            AddExcellentOptions(item, group, random);
        }
        else if (group.ItemType == SpecialItemType.Ancient)
        {
            item.HasSkill = item.Definition.CanHaveSkill;
            AddAncientSet(item, random);
        }
        else
        {
            // Other items keep the result of the roll.
        }
    }

    private void AddRandomOptions(GeneratedItem item, IRandomizer random)
    {
        foreach (var pool in item.Definition.OptionPools)
        {
            if (!pool.AddsRandomly || pool.Contains(ItemOptionKind.Excellent) || (this._isClassic && pool.Contains(ItemOptionKind.Guardian)))
            {
                continue;
            }

            var remaining = pool.Options.ToList();
            for (var i = 0; i < pool.MaximumOptionsPerItem; i++)
            {
                if (random.NextRandomBool(pool.AddChance) && TakeRandom(remaining, random) is { } option)
                {
                    item.Add(option, this.SelectLevel(option, random));
                }
            }
        }
    }

    private int SelectLevel(DropOption option, IRandomizer random)
    {
        // The order decides which level a draw gives.
        var levels = option.Levels.Count == 0 ? [] : option.Levels.Append(1).Distinct().Where(level => level <= this._maximumOptionLevel);
        return levels.DefaultIfEmpty(0).ToList().SelectRandom(random);
    }
}
