// <copyright file="CastleSiegeContext.Structures.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <content>The gates and statues, as long as they don't stand on the map.</content>
/// <remarks>Missing: those which stand on the map. The battle has to take their health from there, and to tell them about changes.</remarks>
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
                var maximum = CastleSiegeRules.GetMaximumHealth(this.Configuration, number, state?.LifeLevel ?? 0);
                var health = state?.CurrentHp ?? 0;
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
            state => state.CurrentHp > 0 ? (CastleSiegeNpcOperationResult.RequirementNotMet, 0, 0) : (CastleSiegeNpcOperationResult.Success, price, 0),
            state => (state.DefenseLevel, state.RegenLevel, state.LifeLevel, state.CurrentHp) = (0, 0, 0, CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, 0))).ConfigureAwait(false);
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowBuyResultAsync(result, number, instanceId));
    }

    /// <summary>Repairs a structure completely.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The number of the kind.</param>
    /// <param name="instanceId">The number of the structure.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: one without damage can't be repaired.</remarks>
    public async ValueTask RepairStructureAsync(Player player, uint number, uint instanceId)
    {
        var settings = this.Configuration!;
        int GetMaximum(CastleSiegeNpcState state) => CastleSiegeRules.GetMaximumHealth(settings, state.MonsterNumber, state.LifeLevel);
        var (result, changed) = await this.ChangeStructureAsync(
            player,
            number,
            instanceId,
            state => state.CurrentHp <= 0 || state.CurrentHp >= GetMaximum(state)
                ? (CastleSiegeNpcOperationResult.RequirementNotMet, 0, 0)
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
    /// <remarks>Unconfirmed: only the next level is possible, and more life doesn't repair anything.</remarks>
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
            state => CastleSiegeRules.GetUpgrades(settings, state.MonsterNumber, type) is not { } upgrades ? (CastleSiegeNpcOperationResult.InvalidUpgradeType, 0, 0)
                : level != GetLevel(state, type) + 1 || upgrades.FirstOrDefault(x => x.Level == level) is not { } upgrade ? (CastleSiegeNpcOperationResult.InvalidUpgradeValue, 0, 0)
                : state.CurrentHp <= 0 ? (CastleSiegeNpcOperationResult.RequirementNotMet, 0, 0)
                : (CastleSiegeNpcOperationResult.Success, upgrade.RequiredZen, upgrade.RequiredJewelOfGuardianCount),
            state => (state.DefenseLevel, state.RegenLevel, state.LifeLevel) = type switch
            {
                CastleSiegeUpgradeType.Defense => (level, state.RegenLevel, state.LifeLevel),
                CastleSiegeUpgradeType.Regen => (state.DefenseLevel, level, state.LifeLevel),
                _ => (state.DefenseLevel, state.RegenLevel, level),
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
    /// <remarks>Unconfirmed: a castle without any stored state has all its gates and statues.</remarks>
    internal async ValueTask EnsureStructuresAsync()
    {
        var missing = this.Configuration!.NpcDefinitions
            .Where(x => x.MonsterDefinition?.Number is CastleSiegeRules.GateNumber or CastleSiegeRules.StatueNumber && this.GetStructure(x.MonsterDefinition.Number, x.InstanceId) is null)
            .Select(x => (x.MonsterDefinition!.Number, x.InstanceId, CastleSiegeRules.GetMaximumHealth(this.Configuration, x.MonsterDefinition.Number, 0)))
            .ToList();
        await this.StoreHealthAsync(missing).ConfigureAwait(false);
    }

    /// <summary>Stores the health of gates and statues.</summary>
    /// <param name="structures">The gates and statues.</param>
    /// <returns>The task.</returns>
    internal ValueTask StoreHealthAsync(IReadOnlyCollection<(short Number, byte InstanceId, int Health)> structures) => structures.Count == 0 ? default : this.TakeTurnAsync(async () =>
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
        }).ConfigureAwait(false));

    /// <summary>Stores a reward for each of some characters. They get it as soon as they have room for it.</summary>
    /// <param name="characters">The characters.</param>
    /// <param name="reward">The reward.</param>
    /// <returns>The task.</returns>
    internal ValueTask StoreRewardsAsync(IEnumerable<Guid> characters, ItemDefinition reward) => this._storage.AddRewardsAsync(characters, reward.GetId());

    private static CastleSiegeNpcState? FindStructure(CastleSiegeData data, short number, uint instanceId)
        => data.NpcStates.FirstOrDefault(x => x.MonsterNumber == number && x.InstanceId == instanceId);

    private static async ValueTask<CastleSiegeNpcOperationResult> TryPayAsync(Player player, long price, int jewels, List<(byte Slot, Item Copy)> taken)
    {
        var stones = player.Inventory?.Items.Where(x => x.Definition is { Group: JewelOfGuardianGroup, Number: JewelOfGuardianNumber }).OrderBy(x => x.ItemSlot).Take(jewels).ToList() ?? [];
        if (stones.Count < jewels)
        {
            return CastleSiegeNpcOperationResult.RequirementNotMet;
        }

        if (price > int.MaxValue || !player.TryRemoveMoney((int)price))
        {
            return CastleSiegeNpcOperationResult.InsufficientMoney;
        }

        foreach (var stone in stones)
        {
            var (slot, copy) = (stone.ItemSlot, new TemporaryItem());
            copy.AssignValues(stone);
            if (!await player.TryUseUpAsync(stone).ConfigureAwait(false))
            {
                player.TryRemoveMoney((int)-price);
                await GiveBackAsync(player, taken).ConfigureAwait(false);
                return CastleSiegeNpcOperationResult.Failed;
            }

            taken.Add((slot, copy));
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
        return CastleSiegeNpcOperationResult.Success;
    }

    private static async ValueTask GiveBackAsync(Player player, List<(byte Slot, Item Copy)> taken)
    {
        foreach (var (slot, copy) in taken)
        {
            var item = player.CreateStoredItem(copy);
            if (player.Inventory is { } inventory && await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
            }
        }

        await player.SaveProgressAsync().ConfigureAwait(false);
    }

    /// <summary>Lets an officer of the owner pay for a change of a structure.</summary>
    /// <remarks>Unconfirmed: buying and upgrading have the same conditions as repairing, so both are refused during the battle.</remarks>
    private ValueTask<(CastleSiegeNpcOperationResult Result, CastleSiegeNpcState? State)> ChangeStructureAsync(
        Player player,
        uint number,
        uint instanceId,
        Func<CastleSiegeNpcState, (CastleSiegeNpcOperationResult Result, long Price, int Jewels)> plan,
        Action<CastleSiegeNpcState> change) => player.RunPersistenceExclusiveAsync(async () =>
    {
        (CastleSiegeNpcOperationResult Result, CastleSiegeNpcState? State) result = (CastleSiegeNpcOperationResult.NotAuthorized, null);
        if (!await this.IsOwnerOfficerAsync(player).ConfigureAwait(false))
        {
            return result;
        }

        if (this.IsEventRunning)
        {
            return (CastleSiegeNpcOperationResult.RequirementNotMet, null);
        }

        if (this.Configuration!.NpcDefinitions.All(x => x.MonsterDefinition?.Number != number || x.InstanceId != instanceId))
        {
            return (CastleSiegeNpcOperationResult.NpcNotFound, null);
        }

        var isPaid = false;
        var (price, taken) = (0L, new List<(byte Slot, Item Copy)>());
        try
        {
            await this.TakeTurnAsync(async () => this._data = await this._storage.ChangeAsync(async (storage, data) =>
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
            }).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch when (isPaid)
        {
            player.TryRemoveMoney((int)-price);
            await GiveBackAsync(player, taken).ConfigureAwait(false);
            throw;
        }

        return result;
    });
}
