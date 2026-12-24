// <copyright file="AntidoteConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Consumption;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses an antidote. It ends a poisoning, or without one the slowing down by ice.</summary>
/// <remarks>Unconfirmed: without both it's kept.</remarks>
[Guid("F838B348-DAA5-475B-BCED-41A076D08948")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AntidoteConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.AntidoteConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AntidoteConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    /// <remarks>Unconfirmed: the number of the item. The spec has none.</remarks>
    public override ItemIdentifier Key => new(8, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        => await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            && Antidote.GetRemovedEffect([.. player.MagicEffectList.ActiveEffects.Select(x => x.Id)]) is { } number
            && await player.MagicEffectList.RemoveEffectAsync(number).ConfigureAwait(false);
}
