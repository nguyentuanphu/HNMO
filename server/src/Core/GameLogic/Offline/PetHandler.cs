// <copyright file="PetHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Leads the raven of a character without a client.</summary>
/// <remarks>An unknown order means that it does nothing. A raven which was used up doesn't begin again after a repair.</remarks>
/// <param name="player">The player.</param>
/// <param name="config">The settings.</param>
public sealed class PetHandler(OfflinePlayer player, IMuHelperSettings? config)
{
    private readonly SetPetBehaviourRequestAction _action = new();

    private PetBehaviour _behaviour;
    private bool _isOrdered;

    /// <summary>Tells the raven what to do, and lets it rest when its durability is used up.</summary>
    /// <returns>The task.</returns>
    public ValueTask UpdateAsync()
    {
        if (this._isOrdered && this._behaviour == PetBehaviour.Idle)
        {
            return default;
        }

        this._isOrdered = true;
        var isUsable = config is { UseDarkRaven: true } && player.Inventory?.GetItem(EquipmentSlots.RightHandSlot) is { Durability: > 0 } item && item.IsTrainablePet();
        var wanted = isUsable && config!.DarkRavenMode is (int)PetBehaviour.AttackRandom or (int)PetBehaviour.AttackWithOwner ? (PetBehaviour)config!.DarkRavenMode : PetBehaviour.Idle;
        return this.SetAsync(wanted);
    }

    /// <summary>Lets the raven rest.</summary>
    /// <returns>The task.</returns>
    public ValueTask StopAsync() => this.SetAsync(PetBehaviour.Idle);

    private ValueTask SetAsync(PetBehaviour behaviour)
    {
        if (this._behaviour == behaviour)
        {
            return default;
        }

        this._behaviour = behaviour;
        return this._action.RequestChangeAsync(player, 0, behaviour);
    }
}
