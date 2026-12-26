// <copyright file="ItemSoldToNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a merchant has bought an item, and the money of the player.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the money is the one of the inventory also if nothing was sold.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemSoldToNpcPlugIn_Name), Description = nameof(PlugInResources.ItemSoldToNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8372476A-7FB9-4F6E-A857-41C39C7D377C")]
public class ItemSoldToNpcPlugIn(RemotePlayer player) : IItemSoldToNpcPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemSoldToNpcAsync(bool success) => player.Connection.SendNpcItemSellResultAsync(success, (uint)player.Money);
}
