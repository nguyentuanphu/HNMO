// <copyright file="PlayerShopBuyRequestPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Buys something from the store of another player.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopBuyRequestPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopBuyRequestPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B72F91-9651-433D-AC23-5898B950A09B")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopBuyRequestPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(6, 2);
    private readonly BuyRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopItemBuyRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => PlayerShopItemBuyRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PlayerShopItemBuyRequest message = packet;
        ItemBuyResult failure;
        if (!this._limiter.TryTake(player) || player.CurrentMap?.GetObject(message.PlayerId) is not Player seller)
        {
            failure = ItemBuyResult.NotAvailable;
        }
        else if (seller.SelectedCharacter?.Name != message.PlayerName)
        {
            failure = ItemBuyResult.NameMismatchOrPriceMissing;
        }
        else
        {
            await this._action.BuyItemAsync(player, seller, message.ItemSlot).ConfigureAwait(false);
            return;
        }

        await player.InvokeViewPlugInAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(null, failure, null)).ConfigureAwait(false);
    }
}
