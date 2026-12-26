// <copyright file="PlayerShopRequestItemListPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Properties;
using HNMO.Network.Packets.ClientToServer;
using PlugInResources = HNMO.GameServer.Properties.PlugInResources;

/// <summary>Shows what another player sells.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopRequestItemListPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopRequestItemListPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5A87AD36-1778-4CA4-AE08-B7BC12135C1B")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopRequestItemListPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly StoreItemListRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopItemListRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => PlayerShopItemListRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PlayerShopItemListRequest message = packet;
        if (player.CurrentMap?.GetObject(message.PlayerId) is not Player seller)
        {
            await player.ShowBlueMessageAsync(() => PlayerMessage.OpenStorePlayerNotFound).ConfigureAwait(false);
        }
        else if (seller.SelectedCharacter?.Name != message.PlayerName)
        {
            await player.ShowBlueMessageAsync(() => string.Format(PlayerMessage.Culture, PlayerMessage.PlayerNamesDontMatch, message.PlayerName, seller.SelectedCharacter?.Name)).ConfigureAwait(false);
        }
        else
        {
            await this._action.RequestStoreItemListAsync(player, seller).ConfigureAwait(false);
        }
    }
}
