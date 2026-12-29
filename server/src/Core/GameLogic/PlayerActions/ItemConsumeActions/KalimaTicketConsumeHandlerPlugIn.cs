// <copyright file="KalimaTicketConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Kalima ticket (13:48) to open a Kalima portal.</summary>
[Guid("B2200001-4E12-4F55-9A11-000000000048")]
[PlugIn]
[Display(Name = nameof(PlugInResources.KalimaTicketConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.KalimaTicketConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class KalimaTicketConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(48, 13);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        var kalimaLevel = Math.Clamp(item.Level == 0 ? 1 : (int)item.Level, 1, 7);
        return await KalimaGate.TryOpenAsync(player, kalimaLevel, player.Position).ConfigureAwait(false);
    }
}
