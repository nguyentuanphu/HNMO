// <copyright file="RecoverConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;

/// <summary>Uses something which gives back health, mana or shield, step by step.</summary>
/// <remarks>
/// The steps don't hold up the player, and each one is shown. Unconfirmed: they are calculated with the maximum at the moment of the use, and a
/// step can give a part of a point.
/// </remarks>
public abstract class RecoverConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn, ISupportCustomConfiguration<RecoverConsumeHandlerConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public RecoverConsumeHandlerConfiguration? Configuration { get; set; }

    /// <summary>Gets the attribute of the value which recovers.</summary>
    protected abstract AttributeDefinition CurrentAttribute { get; }

    /// <summary>Gets the attribute of its maximum.</summary>
    protected abstract AttributeDefinition MaximumAttribute { get; }

    /// <inheritdoc />
    public abstract object CreateDefaultConfig();

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        var settings = this.Configuration ?? (RecoverConsumeHandlerConfiguration)this.CreateDefaultConfig();
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false) || !player.TryStartPotionCooldown(settings.CooldownTime))
        {
            return false;
        }

        player.StartRecovery(this.CurrentAttribute, this.MaximumAttribute, settings, item.Level);
        return true;
    }

    /// <summary>Uses a potion for health or mana.</summary>
    public abstract class ManaHealthConsumeHandlerPlugIn : RecoverConsumeHandlerPlugIn
    {
        /// <summary>Gets the size of the potion.</summary>
        protected abstract PotionSize Size { get; }

        /// <inheritdoc />
        public override object CreateDefaultConfig() => Potions.CreateHealthOrMana(this.Size);
    }
}
