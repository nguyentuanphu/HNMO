// <copyright file="PlayerShopOpenedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that the shop of a player is open.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the owner only gets the answer, and the others only the shop.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopOpenedPlugIn_Name), Description = nameof(PlugInResources.PlayerShopOpenedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C61E9A96-57D0-4BF1-9667-62B0C2104314")]
public class PlayerShopOpenedPlugIn(RemotePlayer player) : IPlayerShopOpenedPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerShopOpenedAsync(Player seller) => seller == player
        ? player.Connection.SendPlayerShopOpenSuccessfulAsync()
        : player.InvokeViewPlugInAsync<IShowShopsOfPlayersPlugIn>(x => x.ShowShopsOfPlayersAsync([seller]));

    /// <inheritdoc />
    public ValueTask PlayerShopOpenFailedAsync() => player.Connection.SendPlayerShopOpenSuccessfulAsync(false);
}
