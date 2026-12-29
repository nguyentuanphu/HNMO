// <copyright file="CastleSiegeContext.Structures.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <content>The stored gates and statues.</content>
public partial class CastleSiegeContext
{
    private const byte JewelOfGuardianGroup = 14;
    private const short JewelOfGuardianNumber = 31;

    /// <summary>Shows the gates or the statues. Who isn't an officer of the owner gets an empty list.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the kind.</param>
    /// <returns>The task.</returns>
    public async ValueTask ShowStructuresAsync(Player player, short number)
    {
        List<CastleSiegeNpcInfo> list = [];
        if (await this.IsOwnerOfficerAsync(player).ConfigureAwait(false))
        {
            foreach (var definition in this.Configuration!.NpcDefinitions.Where(x => x.MonsterDefinition?.Number == number).OrderBy(x => x.InstanceId))
            {
                var state = FindStructure(this._data!, number, definition.InstanceId);
                var placed = this.LeadingBattle.Find(number, definition.InstanceId) as CastleSiegeStructure;
                var maximum = placed?.MaximumHealth ?? CastleSiegeRules.GetMaximumHealth(this.Configuration, number, state?.LifeLevel ?? 0);
                var health = placed?.CurrentHealth ?? state?.CurrentHp ?? 0;
                list.Add(new((uint)number, definition.InstanceId, state?.DefenseLevel ?? 0, state?.RegenLevel ?? 0, maximum, health, definition.SpawnX, definition.SpawnY, health > 0));
            }
        }

        player.Show<ICastleSiegeNpcListPlugIn>(x => x.ShowNpcListAsync(list));
    }

    /// <summary>Buys a destroyed structure again, without its upgrades.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the structure.</param>
    /// <returns>The task.</returns>
    public async ValueTask BuyStructureAsync(Player player, uint number, uint instanceId)
    {
        var settings = this.Configuration!;
        var price = number == CastleSiegeRules.GateNumber ? settings.GateBuyPrice : settings.StatueBuyPrice;
        var (result, _) = await this.ChangeStructureAsync(
            player,
            number,
            instanceId,
            CastleSiegeNpcOperationResult.Failed,
            state => state.CurrentHp > 0 ? (CastleSiegeNpcOperationResult.RequirementNotMet, 0, 0) : (CastleSiegeNpcOperationResult.Success, price, 0),
            state => (state.DefenseLevel, state.RegenLevel, state.LifeLevel, state.CurrentHp) = (0, 0, 0, CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, 0))).ConfigureAwait(false);
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowBuyResultAsync(result, number, instanceId));
    }

    /// <summary>Repairs a structure completely.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the structure.</param>
    /// <returns>The task.</returns>
    /// <remarks>One without damage can't be repaired.</remarks>
    public async ValueTask RepairStructureAsync(Player player, uint number, uint instanceId)
    {
        var settings = this.Configuration!;
        int GetMaximum(CastleSiegeNpcState state) => CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, state.LifeLevel);
        var (result, changed) = await this.ChangeStructureAsync(
            player,
            number,
            instanceId,
            CastleSiegeNpcOperationResult.Failed,
            state => state.CurrentHp <= 0 || state.CurrentHp >= GetMaximum(state)
                ? (CastleSiegeNpcOperationResult.Failed, 0, 0)
                : (CastleSiegeNpcOperationResult.Success, CastleSiegeRules.GetRepairPrice(settings, state, GetMaximum(state)), 0),
            state => state.CurrentHp = GetMaximum(state)).ConfigureAwait(false);
        var (health, maximum) = changed is null ? (0, 0) : (changed.CurrentHp, GetMaximum(changed));
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowRepairResultAsync(result, number, instanceId, health, maximum));
    }

    /// <summary>Gives a structure the next level of an upgrade.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the structure.</param>
    /// <param name="type">The kind of upgrade.</param>
    /// <param name="level">The new level.</param>
    /// <returns>The task.</returns>
    /// <remarks>Only the next level is possible. More life doesn't repair anything, so the same health is missing as before.</remarks>
    public async ValueTask UpgradeStructureAsync(Player player, uint number, uint instanceId, CastleSiegeUpgradeType type, byte level)
    {
        var settings = this.Configuration!;
        static byte GetLevel(CastleSiegeNpcState state, CastleSiegeUpgradeType type) => type switch
        {
            CastleSiegeUpgradeType.Defense => state.DefenseLevel,
            CastleSiegeUpgradeType.Regen => state.RegenLevel,
            _ => state.LifeLevel,
        };
        var (result, _) = await this.ChangeStructureAsync(
            player,
            number,
            instanceId,
            CastleSiegeNpcOperationResult.NpcNotFound,
            state => state.CurrentHp <= 0 ? (CastleSiegeNpcOperationResult.NpcNotFound, 0, 0)
                : CastleSiegeRules.GetUpgrades(settings, state.MonsterNumber, type) is not { } upgrades ? (CastleSiegeNpcOperationResult.InvalidUpgradeType, 0, 0)
                : level != GetLevel(state, type) + 1 || upgrades.FirstOrDefault(x => x.Level == level) is not { } upgrade ? (CastleSiegeNpcOperationResult.InvalidUpgradeValue, 0, 0)
                : (CastleSiegeNpcOperationResult.Success, upgrade.RequiredZen, upgrade.RequiredJewelOfGuardianCount),
            state =>
            {
                var maximum = CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, state.LifeLevel);
                (state.DefenseLevel, state.RegenLevel, state.LifeLevel) = type switch
                {
                    CastleSiegeUpgradeType.Defense => (level, state.RegenLevel, state.LifeLevel),
                    CastleSiegeUpgradeType.Regen => (state.DefenseLevel, level, state.LifeLevel),
                    _ => (state.DefenseLevel, state.RegenLevel, level),
                };
                state.CurrentHp += CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, state.LifeLevel) - maximum;
            }).ConfigureAwait(false);
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowUpgradeResultAsync(result, number, instanceId, type, level));
    }

    /// <summary>Gets the state of a gate or a statue.</summary>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the single one.</param>
    /// <returns>The state, or <c>null</c>.</returns>
    internal CastleSiegeNpcState? GetStructure(short number, byte instanceId) => this._data is { } data ? FindStructure(data, number, instanceId) : null;

    /// <summary>Creates the gates and statues which were never there, with their full health.</summary>
    /// <returns>The task.</returns>
    internal ValueTask EnsureStructuresAsync() => this.TakeTurnAsync(this.CreateMissingStructuresAsync);

    /// <summary>Stores the health of gates and statues.</summary>
    /// <param name="structures">The gates and statues.</param>
    /// <returns>The task.</returns>
    internal ValueTask StoreHealthAsync(IReadOnlyCollection<(short Number, byte InstanceId, int Health)> structures)
        => this.TakeTurnAsync(() => this.WriteHealthAsync(structures));

    /// <summary>Stores a reward for each of some characters. They get it as soon as they have room for it.</summary>
    /// <param name="characters">The characters.</param>
    /// <param name="reward">The reward.</param>
    /// <returns>The task.</returns>
    internal ValueTask StoreRewardsAsync(IEnumerable<Guid> characters, ItemDefinition reward) => this._storage.AddRewardsAsync(characters, reward.GetId());

    private static CastleSiegeNpcState? FindStructure(CastleSiegeData data, short number, uint instanceId)
        => data.NpcStates.FirstOrDefault(x => x.MonsterNumber == number && x.InstanceId == instanceId);

    private static bool IsEmptyCastleSeniorWindow(Player player)
        => player.OpenedNpc is { Definition.NpcWindow: NpcWindow.CastleSeniorNPC }
            && player.TradeSession is null
            && player.PlayerState.CurrentState != PlayerState.TradeOpened
            && player.PlayerState.CurrentState != PlayerState.TradeButtonPressed
            && (player.TemporaryStorage is null || !player.TemporaryStorage.Items.Any());

    private static bool IsBusyWithItems(Player player)
    {
        if (IsEmptyCastleSeniorWindow(player))
        {
            return false;
        }

        var currentState = player.PlayerState.CurrentState;
        return player.BackupInventory is not null
            || currentState == PlayerState.TradeOpened
            || currentState == PlayerState.TradeButtonPressed
            || (player.OpenedNpc is { Definition.NpcWindow: var window } && NPC.NpcWindows.IsCrafting(window));
    }

    private static int GetPieces(Item item) => item.IsStackable() ? item.Durability() : 1;

    private static async ValueTask<CastleSiegeNpcOperationResult> TryPayAsync(Player player, long price, int jewels, List<TakenJewels> taken)
    {
        if (price > int.MaxValue || player.Money < price)
        {
            return CastleSiegeNpcOperationResult.InsufficientMoney;
        }

        var stones = player.Inventory?.Items.Where(x => x.Definition is { Group: JewelOfGuardianGroup, Number: JewelOfGuardianNumber }).OrderBy(x => x.ItemSlot).ToList() ?? [];
        if (stones.Sum(GetPieces) < jewels)
        {
            return CastleSiegeNpcOperationResult.RequirementNotMet;
        }

        if (!player.TryRemoveMoney((int)price))
        {
            return CastleSiegeNpcOperationResult.InsufficientMoney;
        }

        for (var i = 0; jewels > 0; i++)
        {
            var (stone, pieces) = (stones[i], GetPieces(stones[i]));
            var (slot, copy, amount) = (stone.ItemSlot, new TemporaryItem(), Math.Min(jewels, pieces));
            copy.AssignValues(stone);
            if (!await player.TryUseUpAsync(stone, amount < pieces ? amount : null).ConfigureAwait(false))
            {
                player.TryRemoveMoney((int)-price);
                await GiveBackAsync(player, taken).ConfigureAwait(false);
                return CastleSiegeNpcOperationResult.Failed;
            }

            jewels -= amount;
            taken.Add(new(slot, copy, amount < pieces ? stone : null));
            if (amount < pieces)
            {
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stone, false));
            }
            else
            {
                player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            }
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
        return CastleSiegeNpcOperationResult.Success;
    }

    private static async ValueTask GiveBackAsync(Player player, List<TakenJewels> taken)
    {
        foreach (var (slot, copy, rest) in taken)
        {
            if (rest is not null)
            {
                rest.Durability = copy.Durability;
                player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(rest, false));
                continue;
            }

            var item = player.CreateStoredItem(copy);
            if (player.Inventory is { } inventory && await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
            }
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
    }

    /// <remarks>Only the one who has the turn may call it. Without a level 0 in the settings nothing is stored, because 0 means destroyed.</remarks>
    private ValueTask CreateMissingStructuresAsync()
    {
        var missing = new List<(short, byte, int)>();
        foreach (var definition in this.Configuration!.NpcDefinitions.Where(x => x.MonsterDefinition is { } kind && CastleSiegeRules.IsStructure(kind.Number)))
        {
            var number = definition.MonsterDefinition!.Number;
            if (this.GetStructure(number, definition.InstanceId) is not null)
            {
                continue;
            }

            if (CastleSiegeRules.GetMaximumHealth(this.Configuration, number, 0) is > 0 and var health)
            {
                missing.Add((number, definition.InstanceId, health));
            }
            else
            {
                this._gameContext.LoggerFactory.CreateLogger<CastleSiegeContext>().LogWarning("The settings have no health for the structure {Number} {Instance} of the castle.", number, definition.InstanceId);
            }
        }

        return this.WriteHealthAsync(missing);
    }

    /// <remarks>Only the one who has the turn may call it.</remarks>
    private async ValueTask WriteHealthAsync(IReadOnlyCollection<(short Number, byte InstanceId, int Health)> structures)
    {
        if (structures.Count == 0)
        {
            return;
        }

        this._data = await this._storage.ChangeAsync((storage, data) =>
        {
            foreach (var (number, instanceId, health) in structures)
            {
                var state = FindStructure(data, number, instanceId);
                if (state is null)
                {
                    state = storage.CreateNew<CastleSiegeNpcState>();
                    (state.MonsterNumber, state.InstanceId) = (number, instanceId);
                    data.NpcStates.Add(state);
                }

                state.CurrentHp = health;
            }

            return default;
        }).ConfigureAwait(false);
    }

    /// <summary>Lets an officer of the owner pay for a change of a structure.</summary>
    private ValueTask<(CastleSiegeNpcOperationResult Result, CastleSiegeNpcState? State)> ChangeStructureAsync(
        Player player,
        uint number,
        uint instanceId,
        CastleSiegeNpcOperationResult unknown,
        Func<CastleSiegeNpcState, (CastleSiegeNpcOperationResult Result, long Price, int Jewels)> plan,
        Action<CastleSiegeNpcState> change) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (this.IsEventRunning || IsBusyWithItems(player))
        {
            return (CastleSiegeNpcOperationResult.Failed, null);
        }

        var isEmptySenior = IsEmptyCastleSeniorWindow(player);

        (CastleSiegeNpcOperationResult Result, CastleSiegeNpcState? State) result = (CastleSiegeNpcOperationResult.NotAuthorized, null);
        if (!await this.IsOwnerOfficerAsync(player).ConfigureAwait(false))
        {
            return result;
        }

        if (this.Configuration!.NpcDefinitions.All(x => x.MonsterDefinition?.Number != number || x.InstanceId != instanceId))
        {
            return (unknown, null);
        }

        var isPaid = false;
        var (price, taken) = (0L, new List<TakenJewels>());
        try
        {
            await this.LeadingBattle.ChangeStructureAsync((short)number, (byte)instanceId, async () =>
            {
                await this.TakeTurnAsync(async () => this._data = await this._storage.ChangeAsync(ChangeAsync).ConfigureAwait(false)).ConfigureAwait(false);
                return isPaid ? result.State : null;
            }).ConfigureAwait(false);

            async ValueTask ChangeAsync(IContext storage, CastleSiegeData data)
            {
                var state = FindStructure(data, (short)number, instanceId);
                (result.Result, price, var jewels) = plan(state ?? new() { MonsterNumber = (short)number, InstanceId = (byte)instanceId });
                result.State = state;
                if (result.Result != CastleSiegeNpcOperationResult.Success)
                {
                    return;
                }

                result.Result = await TryPayAsync(player, price, jewels, taken).ConfigureAwait(false);
                isPaid = result.Result == CastleSiegeNpcOperationResult.Success;
                if (!isPaid)
                {
                    return;
                }

                if (state is null)
                {
                    state = storage.CreateNew<CastleSiegeNpcState>();
                    (state.MonsterNumber, state.InstanceId) = ((short)number, (byte)instanceId);
                    data.NpcStates.Add(state);
                    result.State = state;
                }

                change(state);
            }
        }
        catch when (isPaid)
        {
            player.TryRemoveMoney((int)-price);
            await GiveBackAsync(player, taken).ConfigureAwait(false);
            throw;
        }

        if (result.Result == CastleSiegeNpcOperationResult.Success && isEmptySenior && player.OpenedNpc is { } seniorNpc)
        {
            player.TryBackUp(seniorNpc);
        }

        return result;
    });

    /// <summary>What was taken from a slot.</summary>
    /// <param name="Slot">The slot.</param>
    /// <param name="Copy">What was there before.</param>
    /// <param name="Rest">What is still there, if it wasn't the whole stack.</param>
    private sealed record TakenJewels(byte Slot, Item Copy, Item? Rest);
}
