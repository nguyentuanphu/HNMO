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

    /// <summary>Generates the drops of a kill.</summary>
    /// <param name="kill">The kill.</param>
    /// <returns>The items and the money. The money doesn't include the rate which is applied on pickup.</returns>
    public DropResult GenerateItemDrops(MonsterKill kill)
    {
        var groups = CollectGroups(kill);
        var guaranteed = groups.Where(group => group.Chance >= 1.0).ToList();
        var byChance = groups.Where(group => group.Chance < 1.0).ToList();

        var items = new List<GeneratedItem>();
        var money = this.GenerateDrops(kill, guaranteed, byChance, items);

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
            for (var i = 0; i < repetitions; i++)
            {
                this.GenerateDrops(kill, guaranteed, byChance, items);
            }
        }
        else if (itemRate < 1.0 - RateTolerance)
        {
            items.RemoveAll(_ => !this.Randomizer.NextRandomBool(itemRate));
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

    private static List<DropGroupRule> CollectGroups(MonsterKill kill)
    {
        var groups = kill.Monster.DropItemGroups.ToList();
        if (!kill.Monster.IsDestructible)
        {
            groups.AddRange(kill.CharacterGroups.Concat(kill.MapGroups).Concat(kill.QuestGroups).Where(group => group.IsRelevantFor(kill.Monster)));
        }

        return groups;
    }

    private uint GenerateDrops(MonsterKill kill, List<DropGroupRule> guaranteed, List<DropGroupRule> byChance, List<GeneratedItem> items)
    {
        double GetChance(DropGroupRule group) => group.Chance + (group.IsCommonExcellentGroup ? kill.Rates.ExcellentBonus : 0);

        var money = 0u;
        var totalChance = byChance.Sum(GetChance);
        for (var i = 0; i < kill.Monster.MaximumItemDrops; i++)
        {
            var group = i < guaranteed.Count ? guaranteed[i]
                : byChance.Count > 0 ? this.SelectGroup(byChance, GetChance, totalChance)
                : null;
            if (group is null)
            {
                continue;
            }

            if (group.ItemType == SpecialItemType.Money && group.PossibleItems.Count == 0)
            {
                money += (uint)(kill.GainedExperience + 7);
            }
            else if (this.GenerateItem(kill.Monster, group) is { } item)
            {
                items.Add(item);
            }
            else
            {
                // The group has no fitting item, but it used up the drop.
            }
        }

        return money;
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
        var ownItems = monster.DropItemGroups.Contains(group)
            ? group.PossibleItems
            : group.PossibleItems.Where(item => item.CanDropAtMonsterLevel(monster.Level)).ToList();
        return group.PossibleItems.Count > 0 && ownItems.Count == 0
            ? null
            : this.CreateItem(group, ownItems, monster.Level);
    }

    private GeneratedItem? CreateItem(DropGroupRule group, IReadOnlyList<DropItemDefinition> ownItems, int? monsterLevel)
        => this._items.Create(group, ownItems, monsterLevel, this.Randomizer, this.LevelRandomizer);
}
