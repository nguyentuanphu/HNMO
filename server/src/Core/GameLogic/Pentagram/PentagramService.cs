// <copyright file="PentagramService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pentagram;

using System.Globalization;
using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;

/// <summary>Implements Season 9 Pentagram and Errtel gameplay, persistence, combat integration, and drops.</summary>
public sealed class PentagramService
{
    /// <summary>The state-store section key for persisted Pentagram/Errtel data.</summary>
    public const string StateSectionKey = "pentagram-state";

    /// <summary>The default state file name used with <see cref="IHnmoStateStore"/>.</summary>
    public const string DefaultStateFileName = "pentagram-state.json";

    /// <summary>Sentinel indicating the equipped pentagram slot should be targeted.</summary>
    public const byte EquippedSentinel = 0xFF;

    private const byte ErrtelGroup = 12;
    private const short FirstErrtelNumber = 221;
    private const short LastErrtelNumber = 261;
    private const int MaximumErrtelRanks = 5;

    /// <summary>Initializes a new instance of the <see cref="PentagramService"/> class.</summary>
    /// <param name="stateStore">Retained for binary/source compatibility; pentagram state is stored directly on <see cref="Item"/>.</param>
    /// <param name="stateFileName">Retained for binary/source compatibility; pentagram state is stored directly on <see cref="Item"/>.</param>
    public PentagramService(IHnmoStateStore? stateStore = null, string? stateFileName = DefaultStateFileName)
    {
        _ = stateStore;
        _ = stateFileName;
    }

    /// <summary>Gets the shared process-wide service instance.</summary>
    public static PentagramService Shared { get; } = new();

    /// <summary>Derives the pentagram grade from its <see cref="ItemDefinition.MaximumSockets"/>.</summary>
    /// <param name="definition">The item definition.</param>
    /// <returns>A grade value in <c>-1..3</c>.</returns>
    public static int DeriveGrade(ItemDefinition? definition)
        => definition is null
            ? 0
            : Math.Clamp(definition.MaximumSockets > 0 ? definition.MaximumSockets - 2 : 0, -1, ErrtelSlotText.SlotCount - 2);

    /// <summary>Builds a <see cref="PentagramClash"/> when a monster attacks a Season 9 player, or <c>null</c> when inactive.</summary>
    /// <param name="monster">The attacking monster.</param>
    /// <param name="target">The defending player.</param>
    /// <returns>The clash descriptor, or <c>null</c>.</returns>
    public static PentagramClash? BuildMonsterClash(AttackableNpcBase monster, Player target)
    {
        if (target.GameContext.Realm != RealmKind.SeasonNine
            || SeasonNineSystemsPlugIn.Find(target.GameContext) is not { } plugIn
            || !plugIn.IsActiveFor(target))
        {
            return null;
        }

        var settings = plugIn.Configuration ??= new();
        if (!settings.PentagramEnabled || !settings.PentagramMonstersHaveElements)
        {
            return null;
        }

        var monsterElement = ResolveMonsterElement(settings, monster.Definition.Number, monster.CurrentMap.Definition.Number);
        if (monsterElement == PentagramElement.Undefined)
        {
            return null;
        }

        var defenderElement = PentagramElement.Undefined;
        IPentagramOptions? defenderOptions = null;
        var setBonus = 1.0;
        if (target.Inventory?.GetItem(EquipmentSlots.PentagramSlot) is { } defWorn)
        {
            var defState = Shared.LoadItemState(target, defWorn);
            defenderElement = ResolveElement(defState.Element, defWorn.PentagramElement);
            var defSlots = ErrtelSlotText.Parse(defState.Errtels ?? defWorn.PentagramErrtels);
            defenderOptions = new PentagramOptionsAdapter(defSlots);
            setBonus = PentagramOptionsAdapter.GetSetBonusMultiplier(defenderElement, defSlots, settings.PentagramCriticalBonusPct);
        }

        return new PentagramClash(monsterElement, new PentagramOptionsAdapter([]), defenderElement, defenderOptions)
        {
            IsEnabled = true,
            AdvantagePercent = settings.PentagramElementalAdvantageBonusPct,
            DamageMultiplier = settings.PentagramElementalDamageMultiplier * setBonus,
        };
    }

    /// <summary>Builds a <see cref="PentagramClash"/> for an attack, or <c>null</c> when pentagrams do not apply.</summary>
    /// <param name="attacker">The attacking player.</param>
    /// <param name="target">The attack target.</param>
    /// <returns>The clash descriptor, or <c>null</c> with zero overhead and zero RNG draws.</returns>
    public static PentagramClash? BuildClash(Player attacker, IAttackable target)
    {
        if (attacker.GameContext.Realm != RealmKind.SeasonNine
            || SeasonNineSystemsPlugIn.Find(attacker.GameContext) is not { } plugIn
            || !plugIn.IsActiveFor(attacker))
        {
            return null;
        }

        var settings = plugIn.Configuration ??= new();
        if (!settings.PentagramEnabled || attacker.Inventory?.GetItem(EquipmentSlots.PentagramSlot) is not { } worn)
        {
            return null;
        }

        var attackerState = Shared.LoadItemState(attacker, worn);
        var attackerElement = ResolveElement(attackerState.Element, worn.PentagramElement);
        var attackerSlots = ErrtelSlotText.Parse(attackerState.Errtels ?? worn.PentagramErrtels);
        var attackerOptions = new PentagramOptionsAdapter(attackerSlots);
        var setBonus = PentagramOptionsAdapter.GetSetBonusMultiplier(attackerElement, attackerSlots, settings.PentagramCriticalBonusPct);

        var defenderElement = PentagramElement.Undefined;
        IPentagramOptions? defenderOptions = null;

        if (target is Player defenderPlayer)
        {
            if (defenderPlayer.Inventory?.GetItem(EquipmentSlots.PentagramSlot) is { } defWorn)
            {
                var defState = Shared.LoadItemState(defenderPlayer, defWorn);
                defenderElement = ResolveElement(defState.Element, defWorn.PentagramElement);
                var defSlots = ErrtelSlotText.Parse(defState.Errtels ?? defWorn.PentagramErrtels);
                defenderOptions = new PentagramOptionsAdapter(defSlots);
            }
        }
        else if (target is AttackableNpcBase npc && settings.PentagramMonstersHaveElements)
        {
            defenderElement = ResolveMonsterElement(settings, npc.Definition.Number, npc.CurrentMap.Definition.Number);
        }

        return new PentagramClash(attackerElement, attackerOptions, defenderElement, defenderOptions)
        {
            IsEnabled = true,
            AdvantagePercent = settings.PentagramElementalAdvantageBonusPct,
            DamageMultiplier = settings.PentagramElementalDamageMultiplier * setBonus,
        };
    }

    /// <summary>Creates a Pentagram/Errtel/material drop when configured and eligible; returns <c>null</c> with zero RNG draws otherwise.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="monsterLevel">The killed monster's level.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="random">The randomizer.</param>
    /// <param name="settingsOverride">Optional explicit configuration override for testing.</param>
    /// <returns>The dropped <see cref="ItemDefinition"/>, or <c>null</c>.</returns>
    public static ItemDefinition? TryRollMaterialDrop(
        IGameContext context,
        int monsterLevel,
        short mapNumber,
        IRandomizer random,
        SeasonNineSystemsConfiguration? settingsOverride = null)
    {
        if (context.Realm != RealmKind.SeasonNine)
        {
            return null;
        }

        var settings = settingsOverride ?? SeasonNineSystemsPlugIn.Find(context)?.Configuration;
        if (settings is not { Enabled: true, PentagramEnabled: true, PentagramMaterialsEnabled: true, PentagramDropsOfMonsters: true }
            || monsterLevel < settings.PentagramDropMinimumMonsterLevel)
        {
            return null;
        }

        if (settings.PentagramMaterialDrops.Count > 0)
        {
            foreach (var raw in settings.PentagramMaterialDrops)
            {
                if (!TryAsJsonElement(raw, out var entry))
                {
                    continue;
                }

                var minLevel = GetInt(entry, "minLevel", 0);
                var entryMap = GetOptionalInt(entry, "map");
                if (monsterLevel < minLevel || (entryMap is { } m && m != mapNumber))
                {
                    continue;
                }

                var chance = GetDouble(entry, "chance", 0);
                if (chance <= 0 || !random.NextRandomBool(Math.Clamp(chance, 0, 1)))
                {
                    continue;
                }

                var group = GetInt(entry, "group", -1);
                var number = GetInt(entry, "number", -1);
                if (group >= 0 && number >= 0 && FindActiveItem(context, (byte)group, (short)number) is { } def)
                {
                    return def;
                }
            }

            return null;
        }

        if (settings.PentagramDropChance > 0 && random.NextRandomBool(Math.Clamp(settings.PentagramDropChance, 0, 10_000) / 10_000.0))
        {
            var candidates = context.Configuration.Items.Where(x => x.IsActive && PentagramSlotRules.Accepts(RealmKind.SeasonNine, x.Group, x.Number)).ToList();
            if (candidates.Count > 0)
            {
                return candidates[random.NextInt(0, candidates.Count)];
            }
        }

        if (settings.ErrtelDropChance > 0 && random.NextRandomBool(Math.Clamp(settings.ErrtelDropChance, 0, 10_000) / 10_000.0))
        {
            var candidates = context.Configuration.Items.Where(x => x.IsActive && IsErrtelDefinition(x)).ToList();
            if (candidates.Count > 0)
            {
                return candidates[random.NextInt(0, candidates.Count)];
            }
        }

        return null;
    }

    /// <summary>Builds the live <c>F5:5C</c> JSON state snapshot for a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="settings">The Season 9 configuration.</param>
    /// <param name="ok">Whether the preceding action succeeded.</param>
    /// <param name="code">A short result code.</param>
    /// <param name="message">An optional status message.</param>
    /// <returns>The serialized JSON payload with all array properties non-null.</returns>
    public string BuildStateJson(Player player, SeasonNineSystemsConfiguration settings, bool ok = true, string code = "ok", string? message = null)
    {
        var enabled = IsEnabledFor(player, settings);
        var equippedList = new List<object>();
        var pentagramsList = new List<object>();
        var errtelsList = new List<object>();
        var itemsList = new List<object>();
        var slotsList = new List<object>();
        var gradesList = new List<object>();

        if (enabled && player.Inventory is { } inventory)
        {
            var candidates = inventory.Items.ToList();
            if (inventory.GetItem(EquipmentSlots.PentagramSlot) is { } wornPentagram && candidates.All(x => x.ItemSlot != EquipmentSlots.PentagramSlot))
            {
                candidates.Add(wornPentagram);
            }

            foreach (var item in candidates.OrderBy(x => x.ItemSlot))
            {
                if (item.Definition is not { } def)
                {
                    continue;
                }

                if (PentagramSlotRules.Accepts(player.GameContext.Realm, def.Group, def.Number))
                {
                    var state = this.LoadItemState(player, item);
                    var parsed = ErrtelSlotText.Parse(state.Errtels ?? item.PentagramErrtels);
                    var usableSlots = ErrtelSlotText.GetUsableSlotCount(state.Grade);
                    var slotDtos = Enumerable.Range(0, ErrtelSlotText.SlotCount)
                        .Select(idx => new
                        {
                            index = idx,
                            unlocked = idx < usableSlots,
                            errtel = parsed[idx] is { } slot
                                ? new
                                {
                                    itemNumber = slot.ItemNumber,
                                    element = slot.Element,
                                    options = slot.Options.Select(o => new { index = o.Index, level = o.Level }).ToArray(),
                                }
                                : null,
                        })
                        .ToArray();

                    var entry = new
                    {
                        slot = item.ItemSlot,
                        group = def.Group,
                        number = def.Number,
                        element = state.Element,
                        grade = state.Grade,
                        usableSlots,
                        errtels = slotDtos,
                    };

                    pentagramsList.Add(entry);
                    itemsList.Add(entry);
                    gradesList.Add(new { slot = item.ItemSlot, grade = state.Grade, usableSlots });
                    if (item.ItemSlot == EquipmentSlots.PentagramSlot)
                    {
                        equippedList.Add(entry);
                        slotsList.AddRange(slotDtos);
                    }
                }
                else if (IsErrtelDefinition(def))
                {
                    var errtelEntry = new
                    {
                        slot = item.ItemSlot,
                        group = def.Group,
                        number = def.Number,
                        element = item.PentagramElement,
                        level = item.Level,
                    };
                    errtelsList.Add(errtelEntry);
                    itemsList.Add(errtelEntry);
                }
            }
        }

        return JsonSerializer.Serialize(new
        {
            enabled,
            ok,
            code,
            message = message ?? string.Empty,
            equipped = equippedList,
            pentagrams = pentagramsList,
            errtels = errtelsList,
            items = itemsList,
            slots = slotsList,
            grades = gradesList,
            materialsEnabled = settings.PentagramMaterialsEnabled,
            monstersHaveElements = settings.PentagramMonstersHaveElements,
            criticalBonusPct = settings.PentagramCriticalBonusPct,
            elementalDamageMultiplier = settings.PentagramElementalDamageMultiplier,
            elementalAdvantageBonusPct = settings.PentagramElementalAdvantageBonusPct,
            errtelLevelUpZenPerLevel = settings.ErrtelLevelUpZenPerLevel,
            errtelLevelUpBaseRatePct = settings.ErrtelLevelUpBaseRatePct,
            errtelRankUpZen = settings.ErrtelRankUpZen,
            errtelRankUpRatePct = settings.ErrtelRankUpRatePct,
            errtelExtractZen = settings.ErrtelExtractZen,
        });
    }

    /// <summary>Executes a Pentagram command atomically under player persistence locking.</summary>
    /// <param name="player">The player.</param>
    /// <param name="action">The action code.</param>
    /// <param name="slot">The primary slot argument.</param>
    /// <param name="index">The secondary index argument.</param>
    /// <param name="terms">The tertiary numeric argument.</param>
    /// <param name="settingsOverride">Optional explicit configuration override for testing.</param>
    /// <returns>The command result and updated <c>F5:5C</c> payload.</returns>
    public async ValueTask<PentagramCommandResult> HandleCommandAsync(
        Player player,
        PentagramAction action,
        byte slot,
        byte index,
        uint terms,
        SeasonNineSystemsConfiguration? settingsOverride = null)
    {
        var settings = settingsOverride ?? SeasonNineSystemsPlugIn.Find(player.GameContext)?.Configuration ?? new SeasonNineSystemsConfiguration();
        PentagramCommandResult result = new(false, "disabled", "Pentagram system is not active.", string.Empty);

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (!IsEnabledFor(player, settings))
            {
                result = new(false, "disabled", "Pentagram system is not active.", this.BuildStateJson(player, settings, false, "disabled", "Pentagram system is not active."));
                return;
            }

            if (action == PentagramAction.Refresh)
            {
                result = new(true, "ok", string.Empty, this.BuildStateJson(player, settings));
                return;
            }

            if (IsBusy(player))
            {
                result = this.Fail(player, settings, "busy", "Close open trade or crafting windows first.");
                return;
            }

            result = action switch
            {
                PentagramAction.Equip => await this.EquipAsync(player, settings, slot).ConfigureAwait(false),
                PentagramAction.Unequip => await this.UnequipAsync(player, settings, slot).ConfigureAwait(false),
                PentagramAction.AttachErrtel => await this.AttachErrtelAsync(player, settings, slot, index, terms).ConfigureAwait(false),
                PentagramAction.RemoveErrtel => await this.RemoveErrtelAsync(player, settings, slot, index).ConfigureAwait(false),
                PentagramAction.LevelUpErrtel => await this.LevelUpErrtelAsync(player, settings, slot, index, terms).ConfigureAwait(false),
                PentagramAction.RankUpErrtel => await this.RankUpErrtelAsync(player, settings, slot, terms).ConfigureAwait(false),
                PentagramAction.Mix => await this.MixAsync(player, settings, slot, index, terms).ConfigureAwait(false),
                _ => this.Fail(player, settings, "invalid_action", "Unknown pentagram action."),
            };
        }).ConfigureAwait(false);

        return result;
    }

    /// <summary>Loads pentagram state directly from the <see cref="Item"/> entity columns and definition.</summary>
    /// <param name="player">The owning player.</param>
    /// <param name="item">The pentagram item.</param>
    /// <returns>The resolved item state.</returns>
    public PentagramItemState LoadItemState(Player player, Item item)
    {
        _ = player;
        return new PentagramItemState
        {
            Element = item.PentagramElement,
            Grade = DeriveGrade(item.Definition),
            Errtels = item.PentagramErrtels,
        };
    }

    /// <summary>Persists a pentagram item's state directly onto the <see cref="Item"/> entity columns.</summary>
    /// <param name="player">The owning player.</param>
    /// <param name="item">The pentagram item.</param>
    /// <param name="state">The state to save.</param>
    public void SaveItemState(Player player, Item item, PentagramItemState state)
    {
        _ = player;
        item.PentagramElement = state.Element;
        item.PentagramErrtels = state.Errtels;
    }

    private static bool IsEnabledFor(Player player, SeasonNineSystemsConfiguration settings)
        => settings.Enabled && settings.PentagramEnabled && (!settings.SeasonNineOnly || player.GameContext.Realm == RealmKind.SeasonNine);

    private static bool IsBusy(Player player)
        => player.BackupInventory is not null
            || (player.PlayerState.CurrentState is var state && (state == PlayerState.TradeOpened || state == PlayerState.TradeButtonPressed));

    private static bool IsErrtelDefinition(ItemDefinition definition)
        => definition.Group == ErrtelGroup && definition.Number is >= FirstErrtelNumber and <= LastErrtelNumber;

    private static PentagramElement ResolveElement(byte primary, byte fallback)
    {
        var candidate = primary != 0 ? primary : fallback;
        return Enum.IsDefined((PentagramElement)candidate) ? (PentagramElement)candidate : PentagramElement.Undefined;
    }

    private static PentagramElement ResolveMonsterElement(SeasonNineSystemsConfiguration settings, short monsterNumber, short mapNumber)
    {
        foreach (var raw in settings.MonsterElements)
        {
            if (!TryAsJsonElement(raw, out var entry))
            {
                continue;
            }

            var entryMonster = GetOptionalInt(entry, "monster");
            var entryMap = GetOptionalInt(entry, "map");
            if ((entryMonster is { } mn && mn != monsterNumber) || (entryMap is { } mp && mp != mapNumber))
            {
                continue;
            }

            var element = GetInt(entry, "element", 0);
            if (element > 0 && Enum.IsDefined((PentagramElement)element))
            {
                return (PentagramElement)element;
            }
        }

        return PentagramElement.Undefined;
    }

    private static Item? ResolvePentagram(Player player, byte targetSlot)
    {
        var inventory = player.Inventory;
        if (inventory is null)
        {
            return null;
        }

        var slot = targetSlot == EquippedSentinel ? EquipmentSlots.PentagramSlot : targetSlot;
        var item = inventory.GetItem(slot);
        return item?.Definition is { } def && PentagramSlotRules.Accepts(player.GameContext.Realm, def.Group, def.Number)
            ? item
            : null;
    }

    private static ItemDefinition? FindActiveItem(IGameContext context, byte group, short number)
        => context.Configuration.Items.FirstOrDefault(x => x.IsActive && x.Group == group && x.Number == number);

    private static bool TryAsJsonElement(object? raw, out JsonElement element)
    {
        if (raw is JsonElement je && je.ValueKind == JsonValueKind.Object)
        {
            element = je;
            return true;
        }

        if (raw is not null)
        {
            try
            {
                var doc = JsonSerializer.SerializeToElement(raw);
                if (doc.ValueKind == JsonValueKind.Object)
                {
                    element = doc;
                    return true;
                }
            }
            catch (JsonException)
            {
            }
        }

        element = default;
        return false;
    }

    private static int GetInt(JsonElement element, string name, int fallback)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.TryGetInt32(out var value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static int? GetOptionalInt(JsonElement element, string name)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.TryGetInt32(out var value))
            {
                return value;
            }
        }

        return null;
    }

    private static double GetDouble(JsonElement element, string name, double fallback)
    {
        foreach (var prop in element.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase) && prop.Value.TryGetDouble(out var value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static bool TryFindInventoryItems(Player player, byte group, short number, int requiredCount, out List<Item> found)
    {
        found = [];
        if (requiredCount <= 0 || player.Inventory is not { } inventory)
        {
            return requiredCount <= 0;
        }

        foreach (var item in inventory.Items.Where(x => x.ItemSlot >= StorageLayout.Inventory.SingleSlotCount && x.Definition is { } d && d.Group == group && d.Number == number))
        {
            found.Add(item);
            if (found.Count >= requiredCount)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryResolveLevelUpMaterial(SeasonNineSystemsConfiguration settings, int targetLevel, out byte group, out short number, out int count)
    {
        group = 0;
        number = 0;
        count = 0;
        foreach (var raw in settings.ErrtelLevelUpMaterials)
        {
            if (!TryAsJsonElement(raw, out var entry))
            {
                continue;
            }

            if (GetOptionalInt(entry, "level") is { } lvl && lvl != targetLevel)
            {
                continue;
            }

            var g = GetInt(entry, "group", -1);
            var n = GetInt(entry, "number", -1);
            var c = GetInt(entry, "count", 1);
            if (g >= 0 && n >= 0 && c > 0)
            {
                group = (byte)g;
                number = (short)n;
                count = c;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetRankUpCap(SeasonNineSystemsConfiguration settings, out int maxRanks)
    {
        maxRanks = MaximumErrtelRanks;
        if (settings.ErrtelRankUps.Count == 0)
        {
            return true;
        }

        var found = 0;
        foreach (var raw in settings.ErrtelRankUps)
        {
            if (TryAsJsonElement(raw, out var entry))
            {
                found = Math.Max(found, GetInt(entry, "rank", 0));
            }
        }

        maxRanks = found > 0 ? Math.Clamp(found, 1, MaximumErrtelRanks) : MaximumErrtelRanks;
        return true;
    }

    private static int GetExtractionRate(SeasonNineSystemsConfiguration settings, int bonusPct)
    {
        var baseRate = 100;
        foreach (var raw in settings.ErrtelExtractionRates)
        {
            if (TryAsJsonElement(raw, out var entry))
            {
                var configured = GetOptionalInt(entry, "rate");
                if (configured is { } r)
                {
                    baseRate = r;
                    break;
                }
            }
        }

        return Math.Clamp(baseRate + bonusPct, 0, 100);
    }

    private static List<ConsumedItemSnapshot> SnapshotItems(IReadOnlyList<Item> items)
    {
        var snapshots = new List<ConsumedItemSnapshot>(items.Count);
        foreach (var item in items)
        {
            if (item.Definition is { } definition)
            {
                var options = item.ItemOptions
                    .Where(l => l.ItemOption is not null)
                    .Select(l => (l.ItemOption!, l.Level))
                    .ToList();
                var setGroups = item.ItemSetGroups.ToList();
                snapshots.Add(new ConsumedItemSnapshot(
                    (item as Persistence.IIdentifiable)?.Id ?? Guid.Empty,
                    item.ItemSlot,
                    definition,
                    item.Level,
                    item.Durability,
                    item.PentagramElement,
                    item.PentagramErrtels,
                    item.HasSkill,
                    item.SocketCount,
                    options,
                    setGroups));
            }
        }

        return snapshots;
    }

    private static async ValueTask RestoreItemsAsync(Player player, IInventoryStorage inventory, IReadOnlyList<ConsumedItemSnapshot> snapshots)
    {
        foreach (var snap in snapshots)
        {
            var restored = snap.Id != Guid.Empty
                ? (Item)player.PersistenceContext.CreateNewWithId(typeof(Item), snap.Id)
                : player.PersistenceContext.CreateNew<Item>();
            restored.Definition = snap.Definition;
            restored.Level = snap.Level;
            restored.Durability = snap.Durability;
            restored.PentagramElement = snap.PentagramElement;
            restored.PentagramErrtels = snap.PentagramErrtels;
            restored.HasSkill = snap.HasSkill;
            restored.SocketCount = snap.SocketCount;
            foreach (var (option, level) in snap.Options)
            {
                var link = player.PersistenceContext.CreateNew<ItemOptionLink>();
                link.ItemOption = option;
                link.Level = level;
                restored.ItemOptions.Add(link);
            }

            foreach (var setGroup in snap.SetGroups)
            {
                restored.ItemSetGroups.Add(setGroup);
            }

            if (!await inventory.AddItemAsync(snap.Slot, restored).ConfigureAwait(false))
            {
                await inventory.AddItemAsync(restored).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask<PentagramCommandResult> EquipAsync(Player player, SeasonNineSystemsConfiguration settings, byte fromSlot)
    {
        if (player.Inventory is not { } inventory || inventory.GetItem(fromSlot) is not { } item || item.Definition is not { } def)
        {
            return this.Fail(player, settings, "missing_item", "Pentagram not found.");
        }

        if (!PentagramSlotRules.Accepts(player.GameContext.Realm, def.Group, def.Number))
        {
            return this.Fail(player, settings, "invalid_item", "Item cannot be equipped in the pentagram slot.");
        }

        if (inventory.GetItem(EquipmentSlots.PentagramSlot) is not null)
        {
            return this.Fail(player, settings, "slot_occupied", "Pentagram slot is already occupied.");
        }

        var state = this.LoadItemState(player, item);
        if (inventory is not Storage storage || !storage.TryMove(item, storage, EquipmentSlots.PentagramSlot))
        {
            return this.Fail(player, settings, "move_failed", "Could not equip pentagram.");
        }

        this.SaveItemState(player, item, state);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            storage.TryMove(item, storage, fromSlot);
            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "equipped", "Pentagram equipped.");
    }

    private async ValueTask<PentagramCommandResult> UnequipAsync(Player player, SeasonNineSystemsConfiguration settings, byte toSlot)
    {
        if (player.Inventory is not { } inventory || inventory.GetItem(EquipmentSlots.PentagramSlot) is not { } item)
        {
            return this.Fail(player, settings, "missing_item", "No pentagram is equipped.");
        }

        var destination = toSlot == EquippedSentinel ? inventory.CheckInvSpace(item) : toSlot;
        if (destination is not { } targetSlot || targetSlot < StorageLayout.Inventory.SingleSlotCount || inventory.GetItem(targetSlot) is not null)
        {
            return this.Fail(player, settings, "no_space", "No inventory space to unequip pentagram.");
        }

        var state = this.LoadItemState(player, item);
        if (inventory is not Storage storage || !storage.TryMove(item, storage, targetSlot))
        {
            return this.Fail(player, settings, "move_failed", "Could not unequip pentagram.");
        }

        this.SaveItemState(player, item, state);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            storage.TryMove(item, storage, EquipmentSlots.PentagramSlot);
            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "unequipped", "Pentagram unequipped.");
    }

    private async ValueTask<PentagramCommandResult> AttachErrtelAsync(Player player, SeasonNineSystemsConfiguration settings, byte errtelInvSlot, byte errtelSlotIndex, uint pentagramSlotArg)
    {
        if (player.Inventory is not { } inventory || inventory.GetItem(errtelInvSlot) is not { } errtelItem || errtelItem.Definition is not { } errtelDef || !IsErrtelDefinition(errtelDef))
        {
            return this.Fail(player, settings, "invalid_errtel", "Valid Errtel item not found.");
        }

        var pentagramSlotByte = pentagramSlotArg == 0 ? EquippedSentinel : (byte)Math.Min(pentagramSlotArg, byte.MaxValue);
        if (ResolvePentagram(player, pentagramSlotByte) is not { } pentagram)
        {
            return this.Fail(player, settings, "missing_pentagram", "Target pentagram not found.");
        }

        var state = this.LoadItemState(player, pentagram);
        var usable = ErrtelSlotText.GetUsableSlotCount(state.Grade);
        if (errtelSlotIndex >= usable)
        {
            return this.Fail(player, settings, "invalid_slot", "Errtel slot is not unlocked.");
        }

        var slots = ErrtelSlotText.Parse(state.Errtels ?? pentagram.PentagramErrtels).ToArray();
        if (slots[errtelSlotIndex] is not null)
        {
            return this.Fail(player, settings, "slot_occupied", "Errtel slot is already occupied.");
        }

        if (state.Element != 0 && errtelItem.PentagramElement != 0 && errtelItem.PentagramElement != state.Element)
        {
            return this.Fail(player, settings, "element_mismatch", "Errtel element does not match pentagram element.");
        }

        if (!await inventory.RemoveItemAsync(errtelItem).ConfigureAwait(false))
        {
            return this.Fail(player, settings, "remove_failed", "Could not remove Errtel from inventory.");
        }

        var prevElement = pentagram.PentagramElement;
        var prevErrtels = pentagram.PentagramErrtels;
        var elementByte = errtelItem.PentagramElement != 0 ? errtelItem.PentagramElement : state.Element;
        var initialLevel = Math.Clamp((int)errtelItem.Level, 1, ErrtelSlotText.MaximumLevel);
        slots[errtelSlotIndex] = new ErrtelSlot(errtelDef.Number, elementByte, [new ErrtelOption(0, initialLevel)]);
        state.Errtels = ErrtelSlotText.Format(slots);

        this.SaveItemState(player, pentagram, state);
        await player.PersistenceContext.DeleteAsync(errtelItem).ConfigureAwait(false);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            pentagram.PentagramElement = prevElement;
            pentagram.PentagramErrtels = prevErrtels;
            var restoredErrtel = player.PersistenceContext.CreateNew<Item>();
            restoredErrtel.Definition = errtelDef;
            restoredErrtel.Level = errtelItem.Level;
            restoredErrtel.Durability = errtelItem.Durability;
            restoredErrtel.PentagramElement = errtelItem.PentagramElement;
            await inventory.AddItemAsync(errtelInvSlot, restoredErrtel).ConfigureAwait(false);
            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "attached", "Errtel attached.");
    }

    private async ValueTask<PentagramCommandResult> RemoveErrtelAsync(Player player, SeasonNineSystemsConfiguration settings, byte errtelSlotIndex, byte pentagramSlotArg)
    {
        var slotByte = pentagramSlotArg == 0 ? EquippedSentinel : pentagramSlotArg;
        if (player.Inventory is not { } inventory || ResolvePentagram(player, slotByte) is not { } pentagram)
        {
            return this.Fail(player, settings, "missing_pentagram", "Target pentagram not found.");
        }

        var state = this.LoadItemState(player, pentagram);
        var slots = ErrtelSlotText.Parse(state.Errtels ?? pentagram.PentagramErrtels).ToArray();
        if (errtelSlotIndex >= ErrtelSlotText.SlotCount || slots[errtelSlotIndex] is not { } removed)
        {
            return this.Fail(player, settings, "empty_slot", "Errtel slot is empty.");
        }

        var cost = Math.Max(0, settings.ErrtelExtractZen);
        var errtelDef = FindActiveItem(player.GameContext, ErrtelGroup, removed.ItemNumber);
        Item? returnedItem = null;
        if (errtelDef is not null)
        {
            returnedItem = player.PersistenceContext.CreateNew<Item>();
            returnedItem.Definition = errtelDef;
            returnedItem.Level = (byte)Math.Clamp(removed.Options.FirstOrDefault().Level, 0, errtelDef.MaximumItemLevel > 0 ? errtelDef.MaximumItemLevel : 10);
            returnedItem.Durability = Math.Max((byte)1, errtelDef.Durability);
            returnedItem.PentagramElement = removed.Element;
            if (inventory.CheckInvSpace(returnedItem) is null)
            {
                await player.PersistenceContext.DeleteAsync(returnedItem).ConfigureAwait(false);
                return this.Fail(player, settings, "no_space", "Not enough inventory space to extract Errtel.");
            }
        }

        if (cost > 0 && !player.TryRemoveMoney(cost))
        {
            if (returnedItem is not null)
            {
                await player.PersistenceContext.DeleteAsync(returnedItem).ConfigureAwait(false);
            }

            return this.Fail(player, settings, "not_enough_zen", "Not enough Zen to extract Errtel.");
        }

        var prevElement = pentagram.PentagramElement;
        var prevErrtels = pentagram.PentagramErrtels;
        var rate = GetExtractionRate(settings, settings.PentagramErrtelExtractBonusPct);
        var succeeded = player.Random.NextRandomBool(rate);
        slots[errtelSlotIndex] = null;
        state.Errtels = ErrtelSlotText.Format(slots);
        this.SaveItemState(player, pentagram, state);

        if (succeeded && returnedItem is not null)
        {
            await inventory.AddItemAsync(returnedItem).ConfigureAwait(false);
            if (!await player.SaveProgressAsync().ConfigureAwait(false))
            {
                await inventory.RemoveItemAsync(returnedItem).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(returnedItem).ConfigureAwait(false);
                pentagram.PentagramElement = prevElement;
                pentagram.PentagramErrtels = prevErrtels;
                if (cost > 0)
                {
                    player.TryAddMoney(cost);
                }

                return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
            }

            return this.Ok(player, settings, "removed", "Errtel extracted.");
        }

        if (returnedItem is not null)
        {
            await player.PersistenceContext.DeleteAsync(returnedItem).ConfigureAwait(false);
        }

        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            pentagram.PentagramElement = prevElement;
            pentagram.PentagramErrtels = prevErrtels;
            if (cost > 0)
            {
                player.TryAddMoney(cost);
            }

            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Fail(player, settings, "extract_failed", "Errtel extraction failed.");
    }

    private async ValueTask<PentagramCommandResult> LevelUpErrtelAsync(Player player, SeasonNineSystemsConfiguration settings, byte errtelSlotIndex, byte optionIndex, uint pentagramSlotArg)
    {
        var slotByte = pentagramSlotArg == 0 ? EquippedSentinel : (byte)Math.Min(pentagramSlotArg, byte.MaxValue);
        if (player.Inventory is not { } inventory || ResolvePentagram(player, slotByte) is not { } pentagram)
        {
            return this.Fail(player, settings, "missing_pentagram", "Target pentagram not found.");
        }

        var state = this.LoadItemState(player, pentagram);
        var slots = ErrtelSlotText.Parse(state.Errtels ?? pentagram.PentagramErrtels).ToArray();
        if (errtelSlotIndex >= ErrtelSlotText.SlotCount || slots[errtelSlotIndex] is not { } targetSlot)
        {
            return this.Fail(player, settings, "empty_slot", "Errtel slot is empty.");
        }

        var options = targetSlot.Options.ToList();
        var pos = options.FindIndex(x => x.Index == optionIndex);
        if (pos < 0)
        {
            return this.Fail(player, settings, "invalid_option", "Errtel option not found.");
        }

        var current = options[pos];
        if (current.Level >= ErrtelSlotText.MaximumLevel)
        {
            return this.Fail(player, settings, "max_level", "Errtel option is already at maximum level.");
        }

        List<Item> consumedMaterials = [];
        if (settings.PentagramMaterialsEnabled && TryResolveLevelUpMaterial(settings, current.Level + 1, out var matGroup, out var matNumber, out var matCount))
        {
            if (!TryFindInventoryItems(player, matGroup, matNumber, matCount, out consumedMaterials))
            {
                return this.Fail(player, settings, "missing_material", "Required Errtel level-up material is missing.");
            }
        }

        var cost = Math.Max(0, settings.ErrtelLevelUpZenPerLevel * (current.Level + 1));
        if (cost > 0 && !player.TryRemoveMoney(cost))
        {
            return this.Fail(player, settings, "not_enough_zen", "Not enough Zen to level up Errtel.");
        }

        var materialSnapshots = SnapshotItems(consumedMaterials);
        foreach (var mat in consumedMaterials)
        {
            await inventory.RemoveItemAsync(mat).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(mat).ConfigureAwait(false);
        }

        var rawRate = Math.Max(settings.ErrtelLevelUpMinimumRatePct, settings.ErrtelLevelUpBaseRatePct - (current.Level * settings.ErrtelLevelUpRateStepPct));
        var rate = Math.Clamp(rawRate + settings.PentagramErrtelMixBonusPct, 0, 100);
        if (!player.Random.NextRandomBool(rate))
        {
            await player.SaveProgressAsync().ConfigureAwait(false);
            return this.Fail(player, settings, "level_up_failed", "Errtel level-up failed.");
        }

        var prevErrtels = pentagram.PentagramErrtels;
        options[pos] = current with { Level = current.Level + 1 };
        slots[errtelSlotIndex] = targetSlot with { Options = options };
        state.Errtels = ErrtelSlotText.Format(slots);
        this.SaveItemState(player, pentagram, state);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            pentagram.PentagramErrtels = prevErrtels;
            await RestoreItemsAsync(player, inventory, materialSnapshots).ConfigureAwait(false);
            if (cost > 0)
            {
                player.TryAddMoney(cost);
            }

            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "leveled_up", "Errtel leveled up.");
    }

    private async ValueTask<PentagramCommandResult> RankUpErrtelAsync(Player player, SeasonNineSystemsConfiguration settings, byte errtelSlotIndex, uint pentagramSlotArg)
    {
        var slotByte = pentagramSlotArg == 0 ? EquippedSentinel : (byte)Math.Min(pentagramSlotArg, byte.MaxValue);
        if (ResolvePentagram(player, slotByte) is not { } pentagram)
        {
            return this.Fail(player, settings, "missing_pentagram", "Target pentagram not found.");
        }

        var state = this.LoadItemState(player, pentagram);
        var slots = ErrtelSlotText.Parse(state.Errtels ?? pentagram.PentagramErrtels).ToArray();
        if (errtelSlotIndex >= ErrtelSlotText.SlotCount || slots[errtelSlotIndex] is not { } targetSlot)
        {
            return this.Fail(player, settings, "empty_slot", "Errtel slot is empty.");
        }

        TryGetRankUpCap(settings, out var maxRanks);
        var options = targetSlot.Options.ToList();
        if (options.Count >= maxRanks)
        {
            return this.Fail(player, settings, "max_rank", "Errtel is already at maximum rank.");
        }

        var cost = Math.Max(0, settings.ErrtelRankUpZen);
        if (cost > 0 && !player.TryRemoveMoney(cost))
        {
            return this.Fail(player, settings, "not_enough_zen", "Not enough Zen to rank up Errtel.");
        }

        var rate = Math.Clamp(settings.ErrtelRankUpRatePct + settings.PentagramErrtelMixBonusPct, 0, 100);
        if (!player.Random.NextRandomBool(rate))
        {
            await player.SaveProgressAsync().ConfigureAwait(false);
            return this.Fail(player, settings, "rank_up_failed", "Errtel rank-up failed.");
        }

        var prevErrtels = pentagram.PentagramErrtels;
        var nextIndex = options.Count == 0 ? 0 : options.Max(x => x.Index) + 1;
        options.Add(new ErrtelOption(nextIndex, 1));
        slots[errtelSlotIndex] = targetSlot with { Options = options };
        state.Errtels = ErrtelSlotText.Format(slots);
        this.SaveItemState(player, pentagram, state);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            pentagram.PentagramErrtels = prevErrtels;
            if (cost > 0)
            {
                player.TryAddMoney(cost);
            }

            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "ranked_up", "Errtel ranked up.");
    }

    private async ValueTask<PentagramCommandResult> MixAsync(Player player, SeasonNineSystemsConfiguration settings, byte mixIndex, byte elementArg, uint terms)
    {
        if (!settings.PentagramMaterialsEnabled)
        {
            return this.Fail(player, settings, "materials_disabled", "Pentagram material mixes are disabled.");
        }

        if (mixIndex >= settings.PentagramMixes.Count || !TryAsJsonElement(settings.PentagramMixes[mixIndex], out var recipe))
        {
            return this.Fail(player, settings, "mix_not_configured", "Pentagram mix recipe not found.");
        }

        var reqGroup = GetInt(recipe, "requiredGroup", -1);
        var reqNumber = GetInt(recipe, "requiredNumber", -1);
        var reqCount = GetInt(recipe, "requiredCount", 1);
        var resGroup = GetInt(recipe, "resultGroup", -1);
        var resNumber = GetInt(recipe, "resultNumber", -1);
        var zenCost = Math.Max(0, GetInt(recipe, "zen", 0));
        var baseRate = Math.Clamp(GetInt(recipe, "rate", 100), 0, 100);

        if (resGroup < 0 || resNumber < 0 || FindActiveItem(player.GameContext, (byte)resGroup, (short)resNumber) is not { } resultDef)
        {
            return this.Fail(player, settings, "invalid_recipe", "Mix result item is unavailable.");
        }

        List<Item> consumed = [];
        if (reqGroup >= 0 && reqNumber >= 0 && !TryFindInventoryItems(player, (byte)reqGroup, (short)reqNumber, reqCount, out consumed))
        {
            return this.Fail(player, settings, "missing_material", "Required mix materials are missing.");
        }

        if (player.Inventory is not { } inventory)
        {
            return this.Fail(player, settings, "no_inventory", "Inventory unavailable.");
        }

        var resultItem = player.PersistenceContext.CreateNew<Item>();
        resultItem.Definition = resultDef;
        resultItem.Durability = Math.Max((byte)1, resultDef.Durability);
        resultItem.PentagramElement = elementArg != 0 ? elementArg : (byte)(terms & 0xFF);
        if (inventory.CheckInvSpace(resultItem) is null)
        {
            await player.PersistenceContext.DeleteAsync(resultItem).ConfigureAwait(false);
            return this.Fail(player, settings, "no_space", "Not enough inventory space.");
        }

        if (zenCost > 0 && !player.TryRemoveMoney(zenCost))
        {
            await player.PersistenceContext.DeleteAsync(resultItem).ConfigureAwait(false);
            return this.Fail(player, settings, "not_enough_zen", "Not enough Zen.");
        }

        var consumedSnapshots = SnapshotItems(consumed);
        foreach (var mat in consumed)
        {
            await inventory.RemoveItemAsync(mat).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(mat).ConfigureAwait(false);
        }

        var rate = Math.Clamp(baseRate + settings.PentagramErrtelMixBonusPct, 0, 100);
        if (!player.Random.NextRandomBool(rate))
        {
            await player.PersistenceContext.DeleteAsync(resultItem).ConfigureAwait(false);
            await player.SaveProgressAsync().ConfigureAwait(false);
            return this.Fail(player, settings, "mix_failed", "Pentagram mix failed.");
        }

        await inventory.AddItemAsync(resultItem).ConfigureAwait(false);
        if (!await player.SaveProgressAsync().ConfigureAwait(false))
        {
            await inventory.RemoveItemAsync(resultItem).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(resultItem).ConfigureAwait(false);
            await RestoreItemsAsync(player, inventory, consumedSnapshots).ConfigureAwait(false);
            if (zenCost > 0)
            {
                player.TryAddMoney(zenCost);
            }

            return this.Fail(player, settings, "save_failed", "Failed to save pentagram changes.");
        }

        return this.Ok(player, settings, "mixed", "Pentagram mix succeeded.");
    }

    private PentagramCommandResult Ok(Player player, SeasonNineSystemsConfiguration settings, string code, string message)
        => new(true, code, message, this.BuildStateJson(player, settings, true, code, message));

    private PentagramCommandResult Fail(Player player, SeasonNineSystemsConfiguration settings, string code, string message)
        => new(false, code, message, this.BuildStateJson(player, settings, false, code, message));

    private readonly record struct ConsumedItemSnapshot(
        Guid Id,
        byte Slot,
        ItemDefinition Definition,
        byte Level,
        double Durability,
        byte PentagramElement,
        string? PentagramErrtels,
        bool HasSkill,
        int SocketCount,
        IReadOnlyList<(IncreasableItemOption Option, int Level)> Options,
        IReadOnlyList<ItemOfItemSet> SetGroups);
}
