// <copyright file="SetPetBehaviourRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;

/// <summary>Tells the pet which the player has in the right hand what to do.</summary>
public class SetPetBehaviourRequestAction
{
    /// <summary>Changes what the pet does.</summary>
    /// <param name="player">The player.</param>
    /// <param name="targetId">The number of the target on the map, if one was chosen.</param>
    /// <param name="behaviour">What the pet has to do.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: an unknown order, or one for a target which isn't there, does nothing.</remarks>
    public ValueTask RequestChangeAsync(Player player, ushort targetId, PetBehaviour behaviour)
    {
        if (!Enum.IsDefined(behaviour)
            || !player.IsAlive
            || player.PetCommandManager is not { } manager
            || player.Inventory?.GetItem(EquipmentSlots.RightHandSlot)?.IsTrainablePet() is not true)
        {
            return default;
        }

        var target = player.CurrentMap?.GetObject(targetId) as IAttackable;
        return behaviour == PetBehaviour.AttackTarget && target is null ? default : manager.SetBehaviourAsync(behaviour, target);
    }
}
