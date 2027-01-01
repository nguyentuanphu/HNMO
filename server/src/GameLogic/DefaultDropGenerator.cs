// <copyright file="DefaultDropGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using Nito.AsyncEx;

/// <summary>
/// The default drop generator.
/// </summary>
public partial class DefaultDropGenerator : IDropGenerator
{
    /// <summary>
    /// The amount of money which is dropped at least, and added to the gained experience.
    /// </summary>
    private const int BaseMoneyDrop = 7;

    /// <summary>100 %, with room for the rounding of a sum of chances.</summary>
    private const double FullChance = 0.9999;

    /// <summary>
    /// The maximum difference between the level of a monster and the drop level of a randomly
    /// selected item, so that a monster doesn't drop items which are far below its level.
    /// It doesn't apply to items which are configured explicitly in a drop item group.
    /// </summary>
    private const int DropLevelMaxGap = 12;

    private const int SkillDropChancePercent = 50;

    private const byte DefaultMaxItemOptionLevelDrop = 3;
    private const byte MinItemOptionLevelDrop = 1;
    private const byte MaxItemOptionLevelDrop = 4;

    /// <summary>
    /// A re-usable list of drop item groups.
    /// </summary>
    private readonly List<DropItemGroup> _chanceDropGroups = new(64);

    /// <summary>
    /// The extra chance of the common excellent drop groups for the kill which is being calculated (a running Happy Hour).
    /// </summary>
    private double _excellentChanceBonus;

    /// <summary>The factor of the difficulty for the chance of jewels, for the kill which is being calculated.</summary>
    private double _jewelFactor = 1;
    private readonly List<DropItemGroup> _guaranteedDropGroups = new(16);
    private readonly HashSet<DropItemGroup> _questDropGroups = new();

    private readonly AsyncLock _lock = new();
    private readonly IRandomizer _randomizer;
    private readonly IList<ItemDefinition> _ancientItems;
    private readonly IList<ItemDefinition> _droppableItems;
    private readonly IList<ItemDefinition>?[] _droppableItemsPerMonsterLevel = new IList<ItemDefinition>?[byte.MaxValue + 1];
    private readonly IList<ItemDefinition>?[] _droppableSocketItemsPerMonsterLevel = new IList<ItemDefinition>?[byte.MaxValue + 1];

    private readonly byte _maxItemOptionLevelDrop;
    private readonly byte _excellentItemDropLevelDelta;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultDropGenerator" /> class.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="randomizer">The randomizer.</param>
    public DefaultDropGenerator(GameConfiguration config, IRandomizer randomizer)
    {
        this._excellentItemDropLevelDelta = config.ExcellentItemDropLevelDelta;
        this._randomizer = randomizer;
        this._maxItemOptionLevelDrop = IsValidOptionLevelDrop(config.MaximumItemOptionLevelDrop)
            ? config.MaximumItemOptionLevelDrop
            : DefaultMaxItemOptionLevelDrop;
        this._droppableItems = config.Items.Where(i => i.DropsFromMonsters).ToList();
        this._ancientItems = this._droppableItems.Where(
            i => i.PossibleItemSetGroups.Any(
                g => g.Options?.PossibleOptions.Any(
                    o => object.Equals(o.OptionType, ItemOptionTypes.AncientOption)) ?? false))
            .ToList();
    }

    /// <summary>
    /// Gets or sets the optional game context used to apply post-drop option plug-ins.
    /// </summary>
    public IGameContext? GameContext { get; set; }

    /// <inheritdoc/>
    public ValueTask<(IEnumerable<Item> Items, uint? Money)> GenerateItemDropsAsync(MonsterDefinition monster, int gainedExperience, Player player)
        => this.GenerateItemDropsAsync(monster, gainedExperience, player, player.CurrentMap?.Definition);

    /// <inheritdoc/>
    public async ValueTask<(IEnumerable<Item> Items, uint? Money)> GenerateItemDropsAsync(MonsterDefinition monster, int gainedExperience, Player player, GameMapDefinition? mapDefinition)
    {
        var character = player.SelectedCharacter;
        var map = mapDefinition ?? player.CurrentMap?.Definition;
        if (map is null)
        {
            return ([], null);
        }

        if (character is null)
        {
            return await this.GenerateKillDropsAsync(monster, gainedExperience, player.GameContext, map).ConfigureAwait(false);
        }

        var questGroups = monster.ObjectKind == NpcObjectKind.Destructible
            ? null
            : await GetQuestItemGroupsAsync(player).ConfigureAwait(false);
        return await this.GenerateKillDropsAsync(monster, gainedExperience, player.GameContext, map, character.DropItemGroups, questGroups, player.Attributes?[Attributes.Stats.BonusItemDropRate] ?? 0).ConfigureAwait(false);
    }

    /// <summary>
    /// Generates the drops of one kill on a map, with all rules of the game server. A kill by a player adds the drop
    /// groups of the character and its quests; the drop test of the admin panel has no player and leaves them out.
    /// The items are temporary: they belong to no persistence context and have no serial.
    /// </summary>
    /// <param name="monster">The monster which got killed.</param>
    /// <param name="gainedExperience">The experience of the kill (relevant for the money drop).</param>
    /// <param name="gameContext">The game context, whose rules and events apply.</param>
    /// <param name="map">The map of the kill.</param>
    /// <param name="characterGroups">The drop groups of the killer's character.</param>
    /// <param name="questGroups">The drop groups of the killer's quests.</param>
    /// <param name="killerItemBonus">The bonus of the killer to the item drops, e.g. 0.5 by a Seal of Wealth.</param>
    /// <returns>The item drops and the money.</returns>
    public async ValueTask<(IEnumerable<Item> Items, uint? Money)> GenerateKillDropsAsync(
        MonsterDefinition monster,
        int gainedExperience,
        IGameContext gameContext,
        GameMapDefinition map,
        IEnumerable<DropItemGroup>? characterGroups = null,
        IEnumerable<DropItemGroup>? questGroups = null,
        float killerItemBonus = 0)
    {
        using var l = await this._lock.LockAsync().ConfigureAwait(false);
        this._guaranteedDropGroups.Clear();
        this._chanceDropGroups.Clear();
        this._questDropGroups.Clear();
        this._excellentChanceBonus = PlugIns.PeriodicTasks.HappyHourPlugIn.GetExcellentDropBonus(gameContext);
        this._jewelFactor = PlugIns.Difficulty.DifficultyPlugIn.GetJewelDropFactor(gameContext);

        if (monster.ObjectKind == NpcObjectKind.Destructible)
        {
            this.PartitionDropGroups(monster.DropItemGroups ?? []);
        }
        else
        {
            this.PartitionDropGroups(monster.DropItemGroups ?? []);
            this.PartitionDropGroups(characterGroups ?? [], monster);
            this.PartitionDropGroups(map.DropItemGroups ?? [], monster);
            this.PartitionDropGroups(questGroups ?? [], monster, isQuestGroup: true);
        }

        uint money = 0;
        var (droppedItems, protectedItems, moneyResult) = this.GenerateDrops(monster, gainedExperience, includeQuestDrops: true);
        if (moneyResult > 0)
        {
            money = PlugIns.GameplayRules.RateTuningPlugIn.GetTableZenOfMap(gameContext, map.Number, (int)monster[Stats.Level], this._randomizer) ?? moneyResult;
        }

        var (mapItemMult, mapZenMult) = PlugIns.GameplayRules.MapRulesPlugIn.GetDropModifiersOfMap(gameContext, map.Number);
        var (_, bonusItemMult, bonusZenMult) = PlugIns.GameplayRules.BonusEventsPlugIn.GetDropModifiersOfMap(gameContext, map.Number, DateTime.UtcNow);

        // A running happy hour or holiday pack adds item drops too; they don't stack: the larger bonus applies.
        var (holidayItemMult, holidayZenMult) = HubBrain.HolidayRuntimeState.GetDropMultipliers();
        bonusItemMult = Math.Max(bonusItemMult, Math.Max(PlugIns.PeriodicTasks.HappyHourPlugIn.GetItemDropMultiplier(gameContext), holidayItemMult));
        bonusZenMult = Math.Max(bonusZenMult, holidayZenMult);
        var rateZenMult = PlugIns.GameplayRules.RateTuningPlugIn.GetZenDropMultiplierOfServer(gameContext);
        var (serverDropMult, serverZenMult) = gameContext is IGameServerContext serverCtx
            ? PlugIns.Vip.GameServerRateStore.OpenDefault().GetRates(serverCtx.Id)
            : (1.0f, 1.0f);
        var totalZenMult = mapZenMult * bonusZenMult * rateZenMult * serverZenMult * PlugIns.Difficulty.DifficultyPlugIn.GetZenDropFactor(gameContext);
        if (money > 0 && Math.Abs(totalZenMult - 1.0) > 0.0001)
        {
            money = (uint)Math.Max(1, Math.Round(money * totalZenMult));
        }

        // E.g. the Seal of Wealth: more items, but not more zen.
        var sealItemMult = 1.0 + Math.Max(0, killerItemBonus);
        var totalItemMult = mapItemMult * bonusItemMult * serverDropMult * sealItemMult * PlugIns.Difficulty.DifficultyPlugIn.GetItemDropFactor(gameContext);
        if (totalItemMult > 1.0001)
        {
            var extraRolls = (int)Math.Floor(totalItemMult - 1.0);
            var fractionalChance = totalItemMult - 1.0 - extraRolls;
            if (fractionalChance > 0 && this._randomizer.NextRandomBool(fractionalChance))
            {
                extraRolls++;
            }

            // The extra rolls of an item drop bonus (map rules, happy hours, server rates) give items only: their zen
            // was added too, so "+30 % item drops" also gave up to +30 % zen. The zen bonuses are the zen multipliers.
            for (var r = 0; r < extraRolls; r++)
            {
                var (extraItems, _, _) = this.GenerateDrops(monster, gainedExperience, includeQuestDrops: false);
                if (extraItems is { Count: > 0 })
                {
                    droppedItems ??= new List<Item>(extraItems.Count);
                    foreach (var extra in extraItems)
                    {
                        droppedItems.Add(extra);
                    }
                }
            }
        }
        else if (totalItemMult < 0.9999 && droppedItems is { Count: > 0 })
        {
            droppedItems = droppedItems
                .Where(item => (protectedItems?.Contains(item) ?? false) || this._randomizer.NextRandomBool(totalItemMult))
                .ToList();
        }

        this._guaranteedDropGroups.Clear();
        this._chanceDropGroups.Clear();
        this._questDropGroups.Clear();
        if (droppedItems is { Count: > 0 })
        {
            FixedItemOptionsPlugIn.ApplyToItems(gameContext, droppedItems, "drop", map.Number, this._randomizer);
        }

        return (droppedItems ?? Enumerable.Empty<Item>(), money > 0 ? money : null);
    }

    /// <inheritdoc/>
    public Item? GenerateItemDrop(DropItemGroup selectedGroup)
    {
        var item = this.GenerateItemDrop(selectedGroup, selectedGroup.PossibleItems);
        if (item is not null)
        {
            FixedItemOptionsPlugIn.ApplyToItems(this.GameContext, [item], "box_event", null, this._randomizer);
        }

        return item;
    }

    /// <inheritdoc/>
    public (Item? Item, uint? Money, ItemDropEffect DropEffect) GenerateItemDrop(IEnumerable<DropItemGroup> groups)
    {
        var group = this.SelectRandomGroup(groups.OrderBy(group => group.Chance), 1.0);
        if (group is null)
        {
            return (null, null, ItemDropEffect.Undefined);
        }

        var dropEffect = ItemDropEffect.Undefined;
        if (group is ItemDropItemGroup itemDropItemGroup)
        {
            dropEffect = itemDropItemGroup.DropEffect;

            if (group.ItemType == SpecialItemType.Money)
            {
                return (null, (uint)itemDropItemGroup.MoneyAmount, dropEffect);
            }
        }

        return (this.GenerateItemDrop(group), null, dropEffect);
    }

    /// <summary>
    /// Gets a random item.
    /// </summary>
    /// <param name="monsterLevel">The monster level.</param>
    /// <param name="isSocketItem">If set to <c>true</c>, it selects only socket items; otherwise, only items without sockets.</param>
    /// <returns>A random item.</returns>
    protected Item? GenerateRandomItem(int monsterLevel, bool isSocketItem)
    {
        var possible = this.GetPossibleList(monsterLevel, isSocketItem);
        var item = this.GenerateRandomItem(possible);
        if (item is null)
        {
            return null;
        }

        item.Level = GetItemLevelByMonsterLevel(item.Definition!, monsterLevel);
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    /// <summary>
    /// Applies random options to the item.
    /// </summary>
    /// <param name="item">The item.</param>
    protected void ApplyRandomOptions(Item item)
    {
        foreach (var option in item.Definition!.PossibleItemOptions.Where(o =>
            o.AddsRandomly &&
            !o.PossibleOptions.Any(po => object.Equals(po.OptionType, ItemOptionTypes.Excellent))))
        {
            this.ApplyOption(item, option);
        }

        if (item.Definition.MaximumSockets > 0)
        {
            item.SocketCount = this.SelectSocketCount(item.Definition, item.Definition.SocketCountTable);
        }

        if (item.CanHaveSkill())
        {
            item.HasSkill = this._randomizer.NextRandomBool(SkillDropChancePercent);
        }
    }

    /// <summary>
    /// Gets a random excellent item.
    /// </summary>
    /// <param name="monsterLevel">The monster level, if it's a monster drop.</param>
    /// <param name="possibleItems">The possible items, if the drop is from an item box (e.g. box of kundun).</param>
    /// <param name="dropGroup">The drop group, which may override the chance and the maximum number of excellent options.</param>
    /// <returns>A random excellent item.</returns>
    protected Item? GenerateRandomExcellentItem(int monsterLevel = 0, ICollection<ItemDefinition>? possibleItems = null, DropItemGroup? dropGroup = null)
    {
        if (monsterLevel < this._excellentItemDropLevelDelta && possibleItems is null)
        {
            return null;
        }

        var possible = possibleItems ?? this.GetPossibleList(monsterLevel - this._excellentItemDropLevelDelta);

        // Socket items can't be excellent unless AllowExcellentPlusSocket is active.
        var allowSocket = SeasonRules.S6S9QuirksEvaluator.IsCurrentToggleActive(static c => c.AllowExcellentPlusSocket);
        var filtered = allowSocket ? possible : possible?.Where(it => it.MaximumSockets == 0).ToList();
        var item = this.GenerateRandomItem(filtered);
        if (item is null)
        {
            return null;
        }

        if (allowSocket && item.Definition!.MaximumSockets > 0)
        {
            item.SocketCount = Math.Min(
                this.SelectSocketCount(item.Definition, item.Definition.SocketCountTable),
                SeasonRules.S6S9QuirksEvaluator.MaxSocketSlots);
        }

        item.HasSkill = item.CanHaveSkill(); // every excellent item got skill

        this.AddRandomExcOptions(item, dropGroup);
        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    /// <summary>
    /// Gets a random ancient item.
    /// </summary>
    /// <returns>A random ancient item.</returns>
    protected Item? GenerateRandomAncient()
    {
        var item = this.GenerateRandomItem(this._ancientItems);
        if (item is null)
        {
            return null;
        }

        item.HasSkill = item.CanHaveSkill(); // every ancient item got skill

        this.ApplyRandomAncientOption(item);
        if (SeasonRules.S6S9QuirksEvaluator.IsCurrentToggleActive(static c => c.AllowAncientPlusExcellent))
        {
            this.AddRandomExcOptions(item, null);
        }

        item.Durability = item.GetMaximumDurabilityOfOnePiece();
        return item;
    }

    private static byte GetItemLevelByMonsterLevel(ItemDefinition itemDefinition, int monsterLevel)
    {
        return Math.Min((byte)((monsterLevel - itemDefinition.DropLevel) / 3), itemDefinition.MaximumItemLevel);
    }

    private static async ValueTask<IEnumerable<DropItemGroup>> GetQuestItemGroupsAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return [];
        }

        if (player.Party is { } party)
        {
            return await party.GetQuestDropItemGroupsAsync(player).ConfigureAwait(false);
        }

        return character.GetQuestDropItemGroups();
    }

    /// <summary>Checks a configured drop group's monster and monster-level restrictions.</summary>
    /// <param name="monsterDefinition">The monster definition.</param>
    /// <param name="group">The candidate group.</param>
    /// <returns>Whether the configured group can apply.</returns>
    public static bool IsGroupRelevant(MonsterDefinition monsterDefinition, DropItemGroup group)
    {
        if (group.MinimumMonsterLevel.HasValue && monsterDefinition[Stats.Level] < group.MinimumMonsterLevel)
        {
            return false;
        }

        if (group.MaximumMonsterLevel.HasValue && monsterDefinition[Stats.Level] > group.MaximumMonsterLevel)
        {
            return false;
        }

        if (group.Monster is { } monster && !monster.Equals(monsterDefinition))
        {
            return false;
        }

        return true;
    }

    private static bool IsValidOptionLevelDrop(byte value)
        => value is >= MinItemOptionLevelDrop and <= MaxItemOptionLevelDrop;

    /// <summary>Checks a configured item's eligible monster level interval.</summary>
    /// <param name="itemDefinition">The configured item.</param>
    /// <param name="monsterLevel">The monster's level.</param>
    /// <returns>Whether the level is inside the configured item interval.</returns>
    public static bool CanDropAtMonsterLevel(ItemDefinition itemDefinition, int monsterLevel)
    {
        if (itemDefinition.DropLevel > monsterLevel)
        {
            return false;
        }

        return itemDefinition.MaximumDropLevel is not { } maxDropLevel || monsterLevel <= maxDropLevel;
    }

    /// <summary>
    /// Checks if a monster of the given level can drop the item from a group which isn't its own.
    /// </summary>
    /// <param name="group">The drop group.</param>
    /// <param name="itemDefinition">The configured item of the group.</param>
    /// <param name="monsterLevel">The monster's level.</param>
    /// <returns>Whether the item can drop.</returns>
    /// <remarks>
    /// A jewel group which starts at a monster level has its own range, which counts instead of the one of the item.
    /// Otherwise, the Jewel of Life never drops from the monsters of level 10 to 69, for which its groups are meant,
    /// because the item starts at level 72. Without a start level, the range of the item applies.
    /// </remarks>
    public static bool CanDropFromGroup(DropItemGroup group, ItemDefinition itemDefinition, int monsterLevel)
        => group is { ItemType: SpecialItemType.Jewel, MinimumMonsterLevel: { } minimumLevel }
            ? monsterLevel >= minimumLevel && (group.MaximumMonsterLevel is not { } maximumLevel || monsterLevel <= maximumLevel)
            : CanDropAtMonsterLevel(itemDefinition, monsterLevel);

    private (List<Item>? Items, HashSet<Item>? ProtectedItems, uint Money) GenerateDrops(MonsterDefinition monster, int gainedExperience, bool includeQuestDrops = true)
    {
        uint money = 0;
        List<Item>? droppedItems = null;
        HashSet<Item>? protectedItems = null;
        var remainingDrops = monster.NumberOfMaximumItemDrops;

        // Guaranteed groups.
        foreach (var group in this._guaranteedDropGroups)
        {
            if (remainingDrops <= 0)
            {
                break;
            }

            if (!includeQuestDrops && this._questDropGroups.Contains(group))
            {
                continue;
            }

            var item = this.GenerateItemDropOrMoney(monster, group, gainedExperience, out var droppedMoney);
            if (item is not null)
            {
                droppedItems ??= new List<Item>(monster.NumberOfMaximumItemDrops);
                droppedItems.Add(item);
                protectedItems ??= new HashSet<Item>(ReferenceEqualityComparer.Instance);
                protectedItems.Add(item);
            }

            if (droppedMoney is not null)
            {
                money += droppedMoney.Value;
            }

            remainingDrops--;
        }

        // Ancient items of the monster itself: a roll of their own, besides the others.
        var ancientGroups = monster.NumberOfMaximumItemDrops > 0 ? GetOwnAncientGroups(monster) : [];
        foreach (var group in ancientGroups)
        {
            if (this._randomizer.NextRandomBool(group.Chance)
                && this.GenerateItemDropOrMoney(monster, group, gainedExperience, out _) is { } ancientItem)
            {
                droppedItems ??= new List<Item>(monster.NumberOfMaximumItemDrops + 1);
                droppedItems.Add(ancientItem);
            }
        }

        // Own groups of the monster which cover 100 %: one roll is theirs, the common groups get the others.
        ICollection<DropItemGroup> chanceGroups = this._chanceDropGroups;
        var ownGroups = GetGuaranteedOwnGroups(monster);
        if (ownGroups.Count > 0 || ancientGroups.Count > 0 || (!includeQuestDrops && this._questDropGroups.Count > 0))
        {
            var filtered = this._chanceDropGroups.Except(ownGroups).Except(ancientGroups);
            if (!includeQuestDrops && this._questDropGroups.Count > 0)
            {
                filtered = filtered.Except(this._questDropGroups);
            }

            chanceGroups = filtered.ToList();
        }

        // Chance based groups.
        if (remainingDrops > 0 && (chanceGroups.Count > 0 || ownGroups.Count > 0))
        {
            double totalChance = 0;
            foreach (var group in chanceGroups)
            {
                totalChance += GetChance(group, this._excellentChanceBonus, this._jewelFactor);
            }

            for (int i = 0; i < remainingDrops; i++)
            {
                var isOwnGuaranteedRoll = i == 0 && ownGroups.Count > 0;
                var group = isOwnGuaranteedRoll
                    ? this.SelectOwnGroup(ownGroups, this._excellentChanceBonus)
                    : this.SelectRandomGroup(chanceGroups, totalChance, this._excellentChanceBonus, this._jewelFactor);
                if (group is null)
                {
                    continue;
                }

                var item = this.GenerateItemDropOrMoney(monster, group, gainedExperience, out var droppedMoney);
                if (item is not null)
                {
                    droppedItems ??= new List<Item>(monster.NumberOfMaximumItemDrops);
                    droppedItems.Add(item);
                    if (isOwnGuaranteedRoll || this._questDropGroups.Contains(group))
                    {
                        protectedItems ??= new HashSet<Item>(ReferenceEqualityComparer.Instance);
                        protectedItems.Add(item);
                    }
                }

                if (droppedMoney is not null)
                {
                    money += droppedMoney.Value;
                }
            }
        }

        return (droppedItems, protectedItems, money);
    }

    /// <summary>
    /// Gets the monster's own groups with a chance, if they add up to 100 %: the monster surely drops one of them, e.g. a boss.
    /// </summary>
    /// <remarks>
    /// Without this rule, they would share their roll with the common groups of the map and lose almost half of it.
    /// A destructible object has no common groups, so nothing changes for it. When they add up to more than 100 %, also by a
    /// bonus for excellent items, their shares shrink in proportion.
    /// </remarks>
    /// <param name="monster">The monster.</param>
    /// <returns>The groups, or none.</returns>
    private static IList<DropItemGroup> GetGuaranteedOwnGroups(MonsterDefinition monster)
    {
        if (monster.ObjectKind == NpcObjectKind.Destructible || monster.DropItemGroups is not { Count: > 0 } groups)
        {
            return [];
        }

        var own = groups.Where(group => group.Chance is > 0 and < 1 && group.ItemType != SpecialItemType.Ancient).ToList();
        return own.Sum(group => group.Chance) >= FullChance ? own : [];
    }

    /// <summary>
    /// Gets the monster's own groups of ancient items with a chance. Each of them is rolled once in a kill, besides the other
    /// rolls, so its chance is the chance of a kill, whatever else the monster and its map drop.
    /// </summary>
    /// <param name="monster">The monster.</param>
    /// <returns>The groups, or none.</returns>
    private static IList<DropItemGroup> GetOwnAncientGroups(MonsterDefinition monster)
        => monster.ObjectKind == NpcObjectKind.Destructible
            ? []
            : monster.DropItemGroups?.Where(group => group.ItemType == SpecialItemType.Ancient && group.Chance is > 0 and < 1).ToList() ?? [];

    private void PartitionDropGroups(IEnumerable<DropItemGroup> groups, MonsterDefinition? monster = null, bool isQuestGroup = false)
    {
        foreach (var group in groups)
        {
            if (monster is not null && !IsGroupRelevant(monster, group))
            {
                continue;
            }

            if (isQuestGroup)
            {
                this._questDropGroups.Add(group);
            }

            if (group.Chance >= 1.0)
            {
                this._guaranteedDropGroups.Add(group);
            }
            else
            {
                this._chanceDropGroups.Add(group);
            }
        }
    }

    private Item? GenerateItemDrop(DropItemGroup selectedGroup, ICollection<ItemDefinition> possibleItems)
    {
        var item = selectedGroup.ItemType switch
        {
            SpecialItemType.Ancient => this.GenerateRandomAncient(),
            SpecialItemType.Excellent => this.GenerateRandomExcellentItem(possibleItems: possibleItems, dropGroup: selectedGroup),
            _ => this.GenerateRandomItem(possibleItems),
        };

        if (item is null)
        {
            return null;
        }

        this.ApplySocketCountTableOfGroup(item, selectedGroup);

        if (selectedGroup is ItemDropItemGroup itemDropItemGroup)
        {
            item.Level = (byte)this._randomizer.NextInt(itemDropItemGroup.MinimumLevel, itemDropItemGroup.MaximumLevel + 1);
        }
        else if (selectedGroup.ItemLevel is { } itemLevel)
        {
            item.Level = itemLevel;
        }
        else
        {
            // no level defined, so it stays at 0.
        }

        item.Level = Math.Min(item.Level, item.Definition!.MaximumItemLevel);

        // The level raises the maximum, so the durability comes last. Otherwise, the item drops already worn.
        if (item.IsWearable() || item.Durability == 0)
        {
            item.Durability = item.GetMaximumDurabilityOfOnePiece();
        }

        return item;
    }

    private void ApplyOption(Item item, ItemOptionDefinition option)
    {
        for (int i = 0; i < option.MaximumOptionsPerItem; i++)
        {
            if (this._randomizer.NextRandomBool(option.AddChance))
            {
                var remainingOptions = option.PossibleOptions.Where(possibleOption => item.ItemOptions.All(link => link.ItemOption != possibleOption));
                var newOption = remainingOptions.SelectRandom(this._randomizer);
                if (newOption is null)
                {
                    break;
                }

                var itemOptionLink = new ItemOptionLink
                {
                    ItemOption = newOption,
                    Level = newOption.LevelDependentOptions
                        .Select(ldo => ldo.Level)
                        .Concat(newOption.LevelDependentOptions.Count > 0 ? [1] : []) // For base def/dmg opts level 1 is not an ItemOptionOfLevel entry
                        .Distinct()
                        .Where(l => l <= this._maxItemOptionLevelDrop)
                        .DefaultIfEmpty(0)
                        .SelectRandom(this._randomizer),
                };
                item.ItemOptions.Add(itemOptionLink);
            }
        }
    }

    private Item? GenerateRandomItem(ICollection<ItemDefinition>? possibleItems)
    {
        if (possibleItems is null || possibleItems.Count == 0)
        {
            return null;
        }

        if (possibleItems.Any(definition => !definition.IsActive))
        {
            possibleItems = possibleItems.Where(definition => definition.IsActive).ToList();
            if (possibleItems.Count == 0)
            {
                return null;
            }
        }

        var item = new TemporaryItem
        {
            Definition = possibleItems.ElementAt(this._randomizer.NextInt(0, possibleItems.Count)),
        };

        this.ApplyRandomOptions(item);

        return item;
    }

    private void ApplyRandomAncientOption(Item item)
    {
        var ancientSet = item.Definition?.PossibleItemSetGroups
            .Where(g => g!.Options?.PossibleOptions.Any(o => object.Equals(o.OptionType, ItemOptionTypes.AncientOption)) ?? false)
            .SelectRandom(this._randomizer);
        if (ancientSet is null)
        {
            return;
        }

        var itemOfSet = ancientSet.Items.First(i => object.Equals(i.ItemDefinition, item.Definition));
        item.ItemSetGroups.Add(itemOfSet);

        // For example: +5str or +10str.
        if (itemOfSet.BonusOption is { } bonusOption)
        {
            var bonusOptionLink = new ItemOptionLink();
            bonusOptionLink.ItemOption = bonusOption;
            bonusOptionLink.Level = bonusOption.LevelDependentOptions.Select(o => o.Level).SelectRandom(this._randomizer);
            item.ItemOptions.Add(bonusOptionLink);
        }
    }

    private void AddRandomExcOptions(Item item, DropItemGroup? dropGroup)
    {
        var excellentOptions = item.Definition!.PossibleItemOptions.FirstOrDefault(
            o => o.PossibleOptions.Any(p => object.Equals(p.OptionType, ItemOptionTypes.Excellent)));

        if (excellentOptions is null)
        {
            return;
        }

        // A drop source, like a specific level of the Box of Kundun, can override the chance and the
        // maximum count of its excellent options. Otherwise, the values of the item definition apply.
        var maximumOptions = Math.Max(0, dropGroup?.ExcellentOptionsMaximumOptionsPerItem ?? excellentOptions.MaximumOptionsPerItem);
        var addChance = dropGroup?.ExcellentOptionsAddChance ?? excellentOptions.AddChance;

        var existingOptionCount = item.ItemOptions.Count(o => object.Equals(o.ItemOption?.OptionType, ItemOptionTypes.Excellent));

        for (int i = existingOptionCount; i < maximumOptions; i++)
        {
            // The drop group may allow more options than the item definition provides. Add each option
            // only once and stop when there is nothing left, instead of searching forever.
            var remainingOptions = excellentOptions.PossibleOptions
                .Where(possibleOption => item.ItemOptions.All(link => !object.Equals(link.ItemOption, possibleOption)))
                .ToList();
            if (remainingOptions.Count == 0)
            {
                break;
            }

            if (i == 0)
            {
                // The first option is always added without a chance
                var newOption = remainingOptions.SelectRandom(this._randomizer);
                if (newOption is not null)
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = newOption });
                }

                continue;
            }

            if (this._randomizer.NextRandomBool(addChance))
            {
                var newOption = remainingOptions.SelectRandom(this._randomizer);
                if (newOption is not null)
                {
                    item.ItemOptions.Add(new ItemOptionLink { ItemOption = newOption });
                }
            }
        }
    }

    private Item? GenerateItemDropOrMoney(MonsterDefinition monster, DropItemGroup selectedGroup, int gainedExperience, out uint? droppedMoney)
    {
        droppedMoney = null;

        if (selectedGroup.PossibleItems?.Count > 0)
        {
            return this.GenerateItemFromGroup(monster, selectedGroup);
        }

        var item = this.GenerateSpecialItem(monster, selectedGroup);
        if (item is not null)
        {
            this.ApplySocketCountTableOfGroup(item, selectedGroup);
        }

        if (item is null && selectedGroup.ItemType == SpecialItemType.Money)
        {
            droppedMoney = (uint)(gainedExperience + BaseMoneyDrop);
        }

        return item;
    }

    private Item? GenerateItemFromGroup(MonsterDefinition monster, DropItemGroup selectedGroup)
    {
        var isDropSpecificForMonster = monster.DropItemGroups.Contains(selectedGroup);
        if (isDropSpecificForMonster)
        {
            return this.GenerateItemDrop(selectedGroup, selectedGroup.PossibleItems!);
        }

        // The items of the group are configured explicitly, so only their own drop level
        // range (or the one of a jewel group) applies. The drop level gap is just for randomly selected items, see GetPossibleList.
        var monsterLevel = (int)monster[Stats.Level];
        var filteredPossibleItems = selectedGroup.PossibleItems!
            .Where(it => CanDropFromGroup(selectedGroup, it, monsterLevel))
            .ToList();

        return this.GenerateItemDrop(selectedGroup, filteredPossibleItems);
    }

    private Item? GenerateSpecialItem(MonsterDefinition monster, DropItemGroup selectedGroup)
    {
        var monsterLevel = (int)monster[Stats.Level];
        return selectedGroup.ItemType switch
        {
            SpecialItemType.Ancient => this.GenerateRandomAncient(),
            SpecialItemType.Excellent => this.GenerateRandomExcellentItem(monsterLevel, dropGroup: selectedGroup),
            SpecialItemType.RandomItem => this.GenerateRandomItem(monsterLevel, false),
            SpecialItemType.SocketItem => this.GenerateRandomItem(monsterLevel, true),
            _ => null,
        };
    }

    /// <summary>
    /// Gets the chance of a drop group, with the extra chance of the common excellent groups (no monster, no items of its own).
    /// </summary>
    /// <param name="group">The group.</param>
    /// <param name="excellentBonus">The extra chance of the common excellent groups.</param>
    /// <param name="jewelFactor">The factor of the chance of jewels.</param>
    /// <returns>The chance.</returns>
    internal static double GetChance(DropItemGroup group, double excellentBonus, double jewelFactor = 1)
        => excellentBonus > 0 && group.ItemType == SpecialItemType.Excellent && group.Monster is null && group.PossibleItems.Count == 0
            ? group.Chance + excellentBonus
            : group.ItemType == SpecialItemType.Jewel ? group.Chance * jewelFactor : group.Chance;

    /// <summary>
    /// Selects one of the own groups of a monster which cover 100 %. Above 100 %, their shares shrink in proportion.
    /// </summary>
    /// <param name="groups">The own groups.</param>
    /// <param name="excellentBonus">The bonus for groups of excellent items.</param>
    /// <returns>The selected group.</returns>
    internal DropItemGroup SelectOwnGroup(IList<DropItemGroup> groups, double excellentBonus)
        => this.SelectRandomGroup(groups, groups.Sum(group => GetChance(group, excellentBonus)), excellentBonus) ?? groups[^1];

    private DropItemGroup? SelectRandomGroup(IEnumerable<DropItemGroup> groups, double totalChance, double excellentBonus = 0, double jewelFactor = 1)
    {
        var remainingThreshold = this._randomizer.NextDouble();
        if (totalChance > 1.0)
        {
            remainingThreshold *= totalChance;
        }

        foreach (var group in groups)
        {
            var chance = GetChance(group, excellentBonus, jewelFactor);
            if (remainingThreshold > chance)
            {
                remainingThreshold -= chance;
            }
            else
            {
                return group;
            }
        }

        return null;
    }

    /// <summary>
    /// Selects the number of sockets of a dropped socket item.
    /// </summary>
    /// <remarks>
    /// Values of the table above <see cref="ItemDefinition.MaximumSockets"/> are never selected.
    /// Without a table, or if the table has no selectable value, the number is selected uniformly
    /// between 1 and <see cref="ItemDefinition.MaximumSockets"/>, so that a socket item never drops without sockets.
    /// </remarks>
    private int SelectSocketCount(ItemDefinition definition, WeightedValueTable? table)
    {
        if (table?.SelectRandomValue(this._randomizer, 1, definition.MaximumSockets) is { } socketCount)
        {
            return socketCount;
        }

        return this._randomizer.NextInt(1, definition.MaximumSockets + 1);
    }

    /// <summary>
    /// Selects the number of sockets of an item again, by the <see cref="DropItemGroup.SocketCountTable"/> of the group
    /// which dropped it, if it has one.
    /// </summary>
    private void ApplySocketCountTableOfGroup(Item item, DropItemGroup group)
    {
        if (group.SocketCountTable is { } table
            && item.Definition is { MaximumSockets: > 0 } definition)
        {
            item.SocketCount = this.SelectSocketCount(definition, table);
        }
    }

    private IList<ItemDefinition>? GetPossibleList(int monsterLevel, bool isSocketItem = false)
    {
        if (monsterLevel is < byte.MinValue or > byte.MaxValue)
        {
            return null;
        }

        var cache = isSocketItem ? this._droppableSocketItemsPerMonsterLevel : this._droppableItemsPerMonsterLevel;
        return cache[monsterLevel]
            ??= (from it in this._droppableItems
                 where CanDropAtMonsterLevel(it, monsterLevel)
                       && (it.DropLevel > monsterLevel - DropLevelMaxGap)
                       && (it.MaximumSockets > 0) == isSocketItem
                 select it).ToList();
    }
}
