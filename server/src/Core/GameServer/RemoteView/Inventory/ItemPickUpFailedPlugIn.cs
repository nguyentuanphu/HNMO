// <copyright file="ItemPickUpFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows why an item stays on the ground.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("F73A2CEE-14BB-4404-A321-767F848E3571")]
public class ItemPickUpFailedPlugIn(RemotePlayer player) : IItemPickUpFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask ItemPickUpFailedAsync(ItemPickFailReason reason) => player.Connection.SendItemPickUpRequestFailedAsync(reason.Convert());
}
