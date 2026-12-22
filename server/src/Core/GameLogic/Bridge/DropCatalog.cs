// <copyright file="DropCatalog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bridge;

using System.Threading;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;

/// <summary>
/// Knows the stored items, monsters and drop groups in the form which the drop rules use, and makes items out of drops.
/// It can be used by several threads.
/// </summary>
/// <remarks>
/// Each object is converted once and kept as long as the catalog. After a change of the configuration, a new catalog is
/// needed. Stored objects are told apart by their identifiers, so each one needs its own, also one which is made at runtime.
/// </remarks>
public sealed class DropCatalog
{
    private readonly Lock _lock = new();
    private readonly Dictionary<ItemDefinition, DropItemDefinition> _items = [];
    private readonly Dictionary<IncreasableItemOption, DropOption> _options = [];
    private readonly Dictionary<MonsterDefinition, DropMonster> _monsters = [];
    private readonly Dictionary<DropItemGroup, DropGroupRule> _groups = [];
    private readonly Dictionary<DropItemDefinition, ItemDefinition> _storedItems = [];
    private readonly Dictionary<DropOption, IncreasableItemOption> _storedOptions = [];
    private readonly Dictionary<ItemSetMembership, ItemOfItemSet> _storedSets = new(ReferenceEqualityComparer.Instance);

    /// <summary>What to do if the running conversion of a monster or group fails; <c>null</c> if none is running.</summary>
    private List<Action>? _undo;

    /// <summary>Initializes a new instance of the <see cref="DropCatalog"/> class.</summary>
    /// <param name="configuration">The stored configuration.</param>
    public DropCatalog(GameConfiguration configuration)
    {
        this.Configuration = new()
        {
            Items = [.. configuration.Items.Select(this.GetItem)],
            MaximumItemOptionLevelDrop = configuration.MaximumItemOptionLevelDrop,
            ExcellentItemDropLevelDelta = configuration.ExcellentItemDropLevelDelta,
        };
    }

    /// <summary>Gets the settings of the drop generation.</summary>
    public DropConfiguration Configuration { get; }

    /// <summary>Gets a kind of monster.</summary>
    /// <param name="monster">The stored monster.</param>
    /// <returns>The monster; always the same object.</returns>
    /// <remarks>Unconfirmed: that a monster without a level counts as level 0.</remarks>
    public DropMonster GetMonster(MonsterDefinition monster)
    {
        return this.ConvertAllOrNothing(() =>
        {
            if (!this._monsters.TryGetValue(monster, out var result))
            {
                var groups = new List<DropGroupRule>();
                result = new()
                {
                    Level = (int)(monster.Attributes.FirstOrDefault(x => x.AttributeDefinition == Stats.Level)?.Value ?? 0),
                    IsDestructible = monster.ObjectKind == NpcObjectKind.Destructible,
                    MaximumItemDrops = monster.NumberOfMaximumItemDrops,
                    DropItemGroups = groups,
                };
                this._monsters.Add(monster, result);
                this._undo!.Add(() => this._monsters.Remove(monster));

                // A group can refer to its monster, so the monster has to be known first.
                groups.AddRange(monster.DropItemGroups.Select(this.GetGroup));
            }

            return result;
        });
    }

    /// <summary>Gets a drop group, which can also be the one of a character, a map, a quest or a box.</summary>
    /// <param name="group">The stored group.</param>
    /// <returns>The group; always the same object.</returns>
    public DropGroupRule GetGroup(DropItemGroup group)
    {
        return this.ConvertAllOrNothing(() =>
        {
            // Converting the monster can already have converted this group.
            var monster = group.Monster is { } definition ? this.GetMonster(definition) : null;
            if (!this._groups.TryGetValue(group, out var result))
            {
                result = this.Convert(group, monster);
                this._groups.Add(group, result);
                this._undo!.Add(() => this._groups.Remove(group));
            }

            return result;
        });
    }

    /// <summary>Makes an item out of a drop.</summary>
    /// <param name="drop">The drop, which was generated with the objects of this catalog.</param>
    /// <returns>The item.</returns>
    /// <exception cref="ArgumentException">The drop comes from another catalog.</exception>
    /// <remarks>Unconfirmed: that an ancient drop becomes an item without a set if the drawn set doesn't list the item.</remarks>
    public TemporaryItem CreateItem(GeneratedItem drop)
    {
        lock (this._lock)
        {
            var item = new TemporaryItem
            {
                Definition = this._storedItems.GetValueOrDefault(drop.Definition) ?? throw new ArgumentException("The drop comes from another catalog.", nameof(drop)),
                Level = (byte)drop.Level,
                Durability = drop.Durability,
                HasSkill = drop.HasSkill,
                SocketCount = drop.SocketCount,
            };
            foreach (var option in drop.Options)
            {
                item.ItemOptions.Add(new ItemOptionLink { ItemOption = this._storedOptions[option.Option], Level = option.Level });
            }

            if (drop.AncientSet is { } set && this._storedSets.TryGetValue(set, out var place))
            {
                item.ItemSetGroups.Add(place);
            }

            return item;
        }
    }

    /// <summary>
    /// Runs a conversion. Monsters and groups refer to each other, so a failure takes back everything since the outermost call.
    /// </summary>
    private T ConvertAllOrNothing<T>(Func<T> convert)
    {
        lock (this._lock)
        {
            if (this._undo is not null)
            {
                return convert();
            }

            this._undo = [];
            try
            {
                return convert();
            }
            catch
            {
                this._undo.ForEach(x => x());
                throw;
            }
            finally
            {
                this._undo = null;
            }
        }
    }

    private DropGroupRule Convert(DropItemGroup group, DropMonster? monster)
    {
        DropItemDefinition[] items = [.. group.PossibleItems.Select(this.GetItem)];
        return group is ItemDropItemGroup box
            ? new BoxDropItemGroup
            {
                Chance = group.Chance,
                ItemType = group.ItemType,
                PossibleItems = items,
                ItemLevel = group.ItemLevel,
                MinimumMonsterLevel = group.MinimumMonsterLevel,
                MaximumMonsterLevel = group.MaximumMonsterLevel,
                Monster = monster,
                MaximumExcellentOptions = group.ExcellentOptionsMaximumOptionsPerItem,
                ExcellentOptionChance = group.ExcellentOptionsAddChance,
                MinimumLevel = box.MinimumLevel,
                MaximumLevel = box.MaximumLevel,
                MoneyAmount = unchecked((uint)box.MoneyAmount),
                DropEffect = box.DropEffect,
            }
            : new DropGroupRule
            {
                Chance = group.Chance,
                ItemType = group.ItemType,
                PossibleItems = items,
                ItemLevel = group.ItemLevel,
                MinimumMonsterLevel = group.MinimumMonsterLevel,
                MaximumMonsterLevel = group.MaximumMonsterLevel,
                Monster = monster,
                MaximumExcellentOptions = group.ExcellentOptionsMaximumOptionsPerItem,
                ExcellentOptionChance = group.ExcellentOptionsAddChance,
            };
    }

    private DropItemDefinition GetItem(ItemDefinition definition)
    {
        if (!this._items.TryGetValue(definition, out var result))
        {
            result = new()
            {
                Number = definition.Number,
                DropLevel = definition.DropLevel,
                MaximumDropLevel = definition.MaximumDropLevel,
                MaximumItemLevel = definition.MaximumItemLevel,
                Durability = definition.Durability,
                MaximumSockets = definition.MaximumSockets,
                IsActive = definition.IsActive,
                DropsFromMonsters = definition.DropsFromMonsters,
                IsWearable = definition.ItemSlot is not null,
                IsTrainablePet = definition.IsTrainablePet(),
                CanHaveSkill = new TemporaryItem { Definition = definition }.CanHaveSkill(),
                OptionPools = [.. definition.PossibleItemOptions.Select(x => new DropOptionPool([.. x.PossibleOptions.Select(this.GetOption)], x.AddChance, x.MaximumOptionsPerItem, x.AddsRandomly))],
                Sets = [.. definition.PossibleItemSetGroups.Select(x => this.GetSet(x, definition))],
            };
            this._items.Add(definition, result);
            this._storedItems.Add(result, definition);
        }

        return result;
    }

    private DropOption GetOption(IncreasableItemOption option)
    {
        if (!this._options.TryGetValue(option, out var result))
        {
            result = new(option.GetKind(), [.. option.LevelDependentOptions.Select(x => x.Level)]);
            this._options.Add(option, result);
            this._storedOptions.Add(result, option);
        }

        return result;
    }

    private ItemSetMembership GetSet(ItemSetGroup set, ItemDefinition definition)
    {
        // A set which doesn't list the item still counts, because the number of sets is the range of a draw.
        var place = set.Items.FirstOrDefault(x => definition.Equals(x.ItemDefinition));
        var result = new ItemSetMembership(set.IsAncient(), place?.BonusOption is { } bonus ? this.GetOption(bonus) : null);
        if (place is not null)
        {
            this._storedSets.Add(result, place);
        }

        return result;
    }
}
