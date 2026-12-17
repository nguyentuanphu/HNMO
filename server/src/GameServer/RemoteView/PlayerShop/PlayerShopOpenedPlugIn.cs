// <copyright file="PlayerShopOpenedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.PlayerShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IPlayerShopOpenedPlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopOpenedPlugIn_Name), Description = nameof(PlugInResources.PlayerShopOpenedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("c61e9a96-57d0-4bf1-9667-62b0c2104314")]
public class PlayerShopOpenedPlugIn : IPlayerShopOpenedPlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerShopOpenedPlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public PlayerShopOpenedPlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc/>
    public async ValueTask PlayerShopOpenedAsync(Player playerWithShop)
    {
        await this._player.InvokeViewPlugInAsync<IShowShopsOfPlayersPlugIn>(p => p.ShowShopsOfPlayersAsync(new List<Player>(1) { playerWithShop })).ConfigureAwait(false);
        if (this._player == playerWithShop)
        {
            // Success of opening the own shop
            await this.SendOpenResultAsync(true).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public ValueTask PlayerShopOpenFailedAsync() => this.SendOpenResultAsync(false);

    private async ValueTask SendOpenResultAsync(bool success)
    {
        if (this._player.Connection is not { } connection)
        {
            return;
        }

        int WritePacket()
        {
            var length = PlayerShopOpenSuccessfulRef.Length;
            var span = connection.Output.GetSpan(length)[..length];
            span.Clear();
            var packet = new PlayerShopOpenSuccessfulRef(span);
            packet.Success = success;
            return packet.Header.Length;
        }

        await connection.SendAsync(WritePacket).ConfigureAwait(false);
    }
}