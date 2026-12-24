// <copyright file="LostMapDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;

/// <summary>Opens a gate to Kalima when a player throws a lost map on the ground. The level of the map is the one of Kalima.</summary>
/// <remarks>Unconfirmed: of several maps in one slot only one is used, and then the client is told that nothing was dropped.</remarks>
[Guid("F6DB10E0-AE7F-4BC6-914F-B858763C5CF7")]
[PlugIn]
[Display(Name = nameof(PlugInResources.LostMapDroppedPlugIn_Name), Description = nameof(PlugInResources.LostMapDroppedPlugIn_Description), ResourceType = typeof(PlugInResources))]
public sealed class LostMapDroppedPlugIn : IItemDropPlugIn
{
    private const byte LostMapGroup = 14;
    private const short LostMapNumber = 28;

    /// <inheritdoc />
    public async ValueTask HandleItemDropAsync(Player player, Item item, Point target, IItemDropPlugIn.ItemDropArguments cancelArgs)
    {
        if (cancelArgs.Cancel || item.Definition is not { Group: LostMapGroup, Number: LostMapNumber })
        {
            return;
        }

        cancelArgs.Cancel = true;
        var level = item.Level;
        var isOneOfMany = item.IsStackable() && item.Durability > 1;
        if (!await player.TryGiveAwayAsync(item, isOneOfMany ? 1 : null, () => KalimaGate.TryOpenAsync(player, level, target)).ConfigureAwait(false))
        {
            return;
        }

        cancelArgs.Success = !isOneOfMany;
        if (isOneOfMany)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(item, true));
        }
    }
}
