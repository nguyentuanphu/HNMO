// <copyright file="DefaultDropGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;

/// <summary>
/// Generates the drops of monsters, boxes and events. Number, order and range of the draws are fixed.
/// </summary>
public sealed class DefaultDropGenerator
{
    private const double RateTolerance = 0.0001;

    private readonly DropItemFactory _items;
    private readonly IRandomizer? _randomizer;
    private readonly IRandomizer? _levelRandomizer;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultDropGenerator"/> class.
    /// </summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="randomizer">The random source; by default the static one.</param>
    /// <param name="levelRandomizer">The random source for the level of options and ancient bonuses; by default always the static one.</param>
    public DefaultDropGenerator(DropConfiguration configuration, IRandomizer? randomizer = null, IRandomizer? levelRandomizer = null)
    {
        this._items = new DropItemFactory(configuration);
        this._randomizer = randomizer;
        this._levelRandomizer = levelRandomizer;
    }

    private IRandomizer Randomizer => this._randomizer ?? Rand.GetRandomizer();

    private IRandomizer LevelRandomizer => this._levelRandomizer ?? Rand.GetRandomizer();

    /// <summary>Returns the monster's own guaranteed drop groups (<c>Chance &gt;= 1.0</c>) for boss drops.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <returns>The guaranteed own groups.</returns>
    public static IReadOnlyList<DropGroupRule> GetGuaranteedOwnGroups(DropMonster monster)
        => [.. monster.DropItemGroups.Where(g => g.Chance >= 1.0)];

    /// <summary>Returns the monster's own ancient drop groups for boss drops.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <returns>The own ancient groups.</returns>
    public static IReadOnlyList<DropGroupRule> GetOwnAncientGroups(DropMonster monster)
        => [.. monster.DropItemGroups.Where(g => g.ItemType == SpecialItemType.Ancient)];

    /// <summary>Generates the drops of a kill.</summary>
    /// <param name="kill">The kill.</param>
    /// <returns>The items and the money. The money doesn't include the rate which is applied on pickup.</returns>
    public DropResult GenerateItemDrops(MonsterKill kill)
    {
        var (groups, questStartIndex, questGroups) = CollectGroups(kill);
        var guaranteedOwn = GetGuaranteedOwnGroups(kill.Monster);
        var guaranteed = new List<DropGroupRule>(guaranteedOwn);
        var ownAncient = new List<DropGroupRule>(GetOwnAncientGroups(kill.Monster).Where(g => g.Chance < 1.0));
        var ownAncientSet = new HashSet<DropGroupRule>(ownAncient);
        var byChance = new List<DropGroupRule>(groups.Count);
        var repeatByChance = new List<DropGroupRule>(groups.Count);
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if ((i < kill.Monster.DropItemGroups.Count && group.Chance >= 1.0)
                || ownAncientSet.Contains(group))
            {
                continue;
            }

            if (group.Chance >= 1.0)
            {
                guaranteed.Add(group);
            }
            else
            {
                byChance.Add(group);
                if (i < questStartIndex)
                {
                    repeatByChance.Add(group);
                }
            }
        }

        var items = new List<GeneratedItem>();
        var protectedItems = new HashSet<GeneratedItem>(ReferenceEqualityComparer.Instance);
        var money = this.GenerateDrops(kill, guaranteed, byChance, items, protectedItems, questGroups);
        this.RollOwnAncientGroups(kill.Monster, ownAncient, items);

        if (money > 0 && kill.ZenTable is { } table)
        {
            money = this.RollMoney(table, kill.Monster.Level);
        }

        var zenRate = kill.Rates.TotalZen;
        if (money > 0 && Math.Abs(zenRate - 1.0) > RateTolerance)
        {
            money = (uint)Math.Max(1, Math.Round(money * zenRate));
        }

        var itemRate = kill.Rates.TotalItems;
        if (itemRate > 1.0 + RateTolerance)
        {
            var whole = Math.Floor(itemRate - 1.0);
            var repetitions = whole + (this.Randomizer.NextRandomBool(itemRate - 1.0 - whole) ? 1 : 0);
            var repeatGuaranteed = guaranteedOwn as List<DropGroupRule> ?? [.. guaranteedOwn];
            for (var i = 0; i < repetitions; i++)
            {
                this.GenerateDrops(kill, repeatGuaranteed, repeatByChance, items, protectedItems: null, questGroups: null);
            }
        }
        else if (itemRate < 1.0 - RateTolerance)
        {
            items.RemoveAll(item => !protectedItems.Contains(item) && !this.Randomizer.NextRandomBool(itemRate));
        }
        else
        {
            // The rate changes nothing.
        }

        return new DropResult(items, money);
    }

    /// <summary>
    /// Generates the content of a box or the reward of an event. The group with the lowest chance comes first. Unlike
    /// the chances of a monster, the ones of a box aren't scaled when their sum exceeds 1.
    /// </summary>
    /// <param name="groups">The groups, of which at most one is selected.</param>
    /// <returns>At most one item, or money.</returns>
    /// <remarks>
    /// There is no monster level here, so groups which need one to find an item give nothing. An excellent group counts
    /// it as 0, and an ancient one doesn't need it: it always takes any ancient item. Only a <see cref="BoxDropItemGroup"/> can give money.
    /// </remarks>
    public DropResult GenerateItemDrop(IEnumerable<DropGroupRule> groups)
    {
        var selected = this.SelectGroup(groups.OrderBy(group => group.Chance).ToList(), group => group.Chance, 1.0);
        var box = selected as BoxDropItemGroup;
        if (selected is null || selected.ItemType == SpecialItemType.Money)
        {
            return new DropResult([], box?.MoneyAmount ?? 0, box?.DropEffect);
        }

        var item = this.GenerateItem(selected);
        return new DropResult(item is null ? [] : [item], 0, box?.DropEffect);
    }

    /// <summary>Generates an item of a group, whatever the chance of the group is.</summary>
    /// <param name="group">The group.</param>
    /// <returns>The item; <c>null</c> if the group has none.</returns>
    public GeneratedItem? GenerateItem(DropGroupRule group)
        => this.CreateItem(group, group.ItemType == SpecialItemType.Ancient ? [] : group.PossibleItems, null);

    private static (List<DropGroupRule> Groups, int QuestStartIndex, HashSet<DropGroupRule> QuestGroups) CollectGroups(MonsterKill kill)
    {
        var groups = new List<DropGroupRule>(kill.Monster.DropItemGroups.Count);
        var questGroups = new HashSet<DropGroupRule>(ReferenceEqualityComparer.Instance);
        foreach (var group in kill.Monster.DropItemGroups)
        {
            groups.Add(group);
        }

        var questStartIndex = int.MaxValue;
        if (!kill.Monster.IsDestructible)
        {
            AddRelevant(kill.CharacterGroups, kill.Monster, groups);
            AddRelevant(kill.MapGroups, kill.Monster, groups);
            questStartIndex = groups.Count;
            AddRelevant(kill.QuestGroups, kill.Monster, groups, questGroups);
        }

        return (groups, questStartIndex, questGroups);

        static void AddRelevant(IReadOnlyList<DropGroupRule> source, DropMonster monster, List<DropGroupRule> target, HashSet<DropGroupRule>? tracked = null)
        {
            for (var i = 0; i < source.Count; i++)
            {
                var group = source[i];
                if (group.IsRelevantFor(monster))
                {
                    target.Add(group);
                    tracked?.Add(group);
                }
            }
        }
    }

    private uint GenerateDrops(
        MonsterKill kill,
        List<DropGroupRule> guaranteed,
        List<DropGroupRule> byChance,
        List<GeneratedItem> items,
        HashSet<GeneratedItem>? protectedItems,
        HashSet<DropGroupRule>? questGroups)
    {
        var excellentBonus = kill.Rates.ExcellentBonus;
        var money = 0u;
        var ownGroups = byChance.Where(g => kill.Monster.DropItemGroups.Contains(g)).ToList();
        var ownSum = ownGroups.Sum(g => g.Chance);
        var rollOwnFirst = ownGroups.Count > 0 && ownSum >= 1.0 - RateTolerance;
        var externalGroups = rollOwnFirst ? byChance.Where(g => !kill.Monster.DropItemGroups.Contains(g)).ToList() : byChance;
        var externalTotal = externalGroups.Sum(g => g.Chance + (g.IsCommonExcellentGroup ? excellentBonus : 0));

        for (var i = 0; i < kill.Monster.MaximumItemDrops; i++)
        {
            DropGroupRule? group;
            var isGuaranteed = i < guaranteed.Count;
            if (isGuaranteed)
            {
                group = guaranteed[i];
            }
            else if (rollOwnFirst && this.SelectGroupWithBonus(ownGroups, 0, ownSum) is { } ownSelected)
            {
                group = ownSelected;
            }
            else
            {
                group = externalGroups.Count > 0 ? this.SelectGroupWithBonus(externalGroups, excellentBonus, externalTotal) : null;
            }

            if (group is null)
            {
                continue;
            }

            if (group.ItemType == SpecialItemType.Money && group.PossibleItems.Count == 0)
            {
                var dropMoney = kill.GainedExperience >= 0 ? kill.GainedExperience + 7 : 0;
                if (dropMoney > 0 && double.IsFinite(dropMoney))
                {
                    money += dropMoney >= uint.MaxValue ? uint.MaxValue : (uint)dropMoney;
                }
            }
            else if (this.GenerateItem(kill.Monster, group) is { } item)
            {
                items.Add(item);
                if (protectedItems is not null && (isGuaranteed || (questGroups?.Contains(group) ?? false)))
                {
                    protectedItems.Add(item);
                }
            }
            else
            {
                // The group has no fitting item, but it used up the drop.
            }
        }

        return money;
    }

    private void RollOwnAncientGroups(DropMonster monster, List<DropGroupRule> ownAncient, List<GeneratedItem> items)
    {
        for (var i = 0; i < ownAncient.Count; i++)
        {
            var group = ownAncient[i];
            if (this.Randomizer.NextRandomBool(group.Chance)
                && this.GenerateItem(monster, group) is { } item)
            {
                items.Add(item);
            }
        }
    }

    private DropGroupRule? SelectGroupWithBonus(List<DropGroupRule> groups, double excellentBonus, double totalChance)
    {
        var remaining = this.Randomizer.NextDouble() * Math.Max(1.0, totalChance);
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            var chance = group.Chance + (group.IsCommonExcellentGroup ? excellentBonus : 0);
            if (remaining <= chance)
            {
                return group;
            }

            remaining -= chance;
        }

        return null;
    }

    private DropGroupRule? SelectGroup(List<DropGroupRule> groups, Func<DropGroupRule, double> getChance, double totalChance)
    {
        var remaining = this.Randomizer.NextDouble() * Math.Max(1.0, totalChance);
        foreach (var group in groups)
        {
            var chance = getChance(group);
            if (remaining <= chance)
            {
                return group;
            }

            remaining -= chance;
        }

        return null;
    }

    private uint RollMoney(ZenTableEntry table, int monsterLevel)
    {
        var amount = (uint)this.Randomizer.NextInt(table.Minimum, table.Maximum + 1);
        return this.Randomizer.NextRandomBool(table.LevelMultiplierChance / 10000.0) ? amount * (uint)Math.Max(1, monsterLevel) : amount;
    }

    private GeneratedItem? GenerateItem(DropMonster monster, DropGroupRule group)
    {
        var ownAncient = GetOwnAncientGroups(monster);
        var isOwnGroup = monster.DropItemGroups.Contains(group) || ownAncient.Contains(group);
        var ownItems = isOwnGroup
            ? group.PossibleItems
            : group.PossibleItems.Where(item =>
                group.MinimumMonsterLevel is { } gMin
                    ? item.CanDropFromGroup(gMin, group.MaximumMonsterLevel)
                    : item.CanDropAtMonsterLevel(monster.Level)).ToList();
        return group.PossibleItems.Count > 0 && ownItems.Count == 0
            ? null
            : this.CreateItem(group, ownItems, monster.Level);
    }

    private GeneratedItem? CreateItem(DropGroupRule group, IReadOnlyList<DropItemDefinition> ownItems, int? monsterLevel)
        => this._items.Create(group, ownItems, monsterLevel, this.Randomizer, this.LevelRandomizer);
}
