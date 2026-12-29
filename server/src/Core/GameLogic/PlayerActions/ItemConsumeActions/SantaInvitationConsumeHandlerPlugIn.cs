// <copyright file="SantaInvitationConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a Santa Invitation (13:66) to warp to Santa's Village (map 62).</summary>
[Guid("B2200007-4E12-4F55-9A11-000000000066")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SantaInvitationConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.SantaInvitationConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SantaInvitationConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const short SantasVillageMapNumber = 62;

    /// <inheritdoc />
    public override ItemIdentifier Key => new(66, 13);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false))
        {
            return false;
        }

        if (player.CurrentMiniGame is not null)
        {
            player.ShowMessage(() => player.GetText("Cannot use Santa Invitation during an event.", "Không thể dùng Thư mời Santa trong sự kiện."));
            return false;
        }

        var village = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == SantasVillageMapNumber && m.IsActive);
        var gate = village?.ExitGates.FirstOrDefault(g => g.IsSpawnGate) ?? village?.ExitGates.FirstOrDefault();
        if (gate is null)
        {
            player.ShowMessage(() => player.GetText("Santa's Village is currently closed.", "Làng Santa hiện đang đóng cửa."));
            return false;
        }

        return await player.WarpToAsync(gate).ConfigureAwait(false);
    }
}
