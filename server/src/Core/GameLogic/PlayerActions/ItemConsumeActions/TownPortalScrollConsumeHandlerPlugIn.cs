// <copyright file="TownPortalScrollConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Uses a town portal scroll. It brings the player to the safe zone of the map.</summary>
/// <remarks>Unconfirmed: to the same place as after a death.</remarks>
[Guid("825C3110-75F1-4157-A189-15B365B4791E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TownPortalScrollConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TownPortalScrollConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TownPortalScrollConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => new(10, 14);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        => await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            && await player.WarpToSafezoneAsync().ConfigureAwait(false);
}
