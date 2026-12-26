// <copyright file="PlayerShopClosedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that the shop of a player is closed.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: everybody gets both packets, the owner too.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopClosedPlugIn_Name), Description = nameof(PlugInResources.PlayerShopClosedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("351CF726-5091-4995-9228-81C089D1DA16")]
public class PlayerShopClosedPlugIn(RemotePlayer player) : IPlayerShopClosedPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerShopClosedAsync(Player playerWithClosedShop)
    {
        var id = playerWithClosedShop.GetId(player);
        await player.Connection.SendClosePlayerShopDialogAsync(id).ConfigureAwait(false);
        await player.Connection.SendPlayerShopClosedAsync(id).ConfigureAwait(false);
    }
}
