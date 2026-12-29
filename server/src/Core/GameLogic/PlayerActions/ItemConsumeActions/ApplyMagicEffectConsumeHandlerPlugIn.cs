// <copyright file="ApplyMagicEffectConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses something which gives the player an effect. It's used for all items with an effect which have no handler of their own.</summary>
/// <remarks>Unconfirmed: the id. The spec has none.</remarks>
[Guid("5F0E2C1A-3B7D-4C86-9E54-A1D27B6F8C30")]
[PlugIn]
public class ApplyMagicEffectConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(0xFF, 0xFF);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (item.Definition?.ConsumeEffect is { } definition
            && player.MagicEffectList.ActiveEffects.Any(x => x.IsPurchased && x.Definition.SubType == definition.SubType))
        {
            player.ShowMessage(() => PlayerMessage.PurchasedBoostIsActive);
            return false;
        }

        return await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            && await this.ApplyAsync(player, item, item.Definition?.ConsumeEffect).ConfigureAwait(false);
    }

    /// <summary>Gives the player an effect.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The used item.</param>
    /// <param name="definition">The kind of effect.</param>
    /// <returns><c>false</c> if there is no such effect, or if it wouldn't last.</returns>
    protected virtual async ValueTask<bool> ApplyAsync(Player player, Item item, MagicEffectDefinition? definition)
    {
        if (definition is null || player.CreateOwnEffect(definition) is not { } effect)
        {
            return false;
        }

        effect.KeepsAcrossLogout = true;
        await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        this.OnApplied(player, item, effect);
        return true;
    }

    /// <summary>The player has got the effect.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The used item.</param>
    /// <param name="effect">The effect.</param>
    protected virtual void OnApplied(Player player, Item item, MagicEffect effect)
    {
    }
}
