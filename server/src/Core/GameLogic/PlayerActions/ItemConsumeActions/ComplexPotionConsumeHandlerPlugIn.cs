// <copyright file="ComplexPotionConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Consumption;

/// <summary>Uses a complex potion, which works like the potions for health and for the shield of the same size at the same time.</summary>
/// <remarks>Unconfirmed: it always works like them without the changes of the host.</remarks>
/// <param name="size">The size.</param>
/// <param name="shieldPercentage">The recovered part of the shield, in percent.</param>
public abstract class ComplexPotionConsumeHandlerPlugIn(PotionSize size, double shieldPercentage) : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        var health = Potions.CreateHealthOrMana(size);
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false) || !player.TryStartPotionCooldown(health.CooldownTime))
        {
            return false;
        }

        player.StartRecovery(Stats.CurrentHealth, Stats.MaximumHealth, health, item.Level);
        player.StartRecovery(Stats.CurrentShield, Stats.MaximumShield, Potions.CreateShield(shieldPercentage), item.Level);
        return true;
    }
}
