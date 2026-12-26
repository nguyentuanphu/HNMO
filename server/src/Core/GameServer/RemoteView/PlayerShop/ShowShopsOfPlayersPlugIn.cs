// <copyright file="ShowShopsOfPlayersPlugIn.cs" company="HNMO">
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

/// <summary>Shows the names of the shops of players.</summary>
/// <param name="player">The player.</param>
/// <remarks>
/// BUG-RV-08: The number of shops has only one byte, but the list isn't divided.
/// BUG-RV-02: A player who has just left keeps a place, which is empty here.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowShopsOfPlayersPlugIn_Name), Description = nameof(PlugInResources.ShowShopsOfPlayersPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("619DF3B3-6559-4336-975F-04A2F5867F38")]
public class ShowShopsOfPlayersPlugIn(RemotePlayer player) : IShowShopsOfPlayersPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowShopsOfPlayersAsync(ICollection<Player> playersWithShop)
    {
        var sellers = playersWithShop.ToList();
        return player.Connection.SendPacketAsync(PlayerShopsRef.GetRequiredSize(sellers.Count), bytes =>
        {
            var packet = new PlayerShopsRef(bytes) { ShopCount = (byte)sellers.Count };
            for (var i = 0; i < sellers.Count; i++)
            {
                if (sellers[i] is { ShopStorage: not null } seller)
                {
                    var entry = packet[i];
                    (entry.PlayerId, entry.StoreName) = (seller.GetId(player), seller.SelectedCharacter?.StoreName.Fit(36) ?? string.Empty);
                }
            }
        });
    }
}
