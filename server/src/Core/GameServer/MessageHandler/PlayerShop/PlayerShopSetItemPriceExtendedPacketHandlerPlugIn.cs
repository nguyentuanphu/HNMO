// <copyright file="PlayerShopSetItemPriceExtendedPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView.PlayerShop;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Sets the price of an item in money, items or coins.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopSetItemPriceExtendedPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E7528764-B648-43D1-A8B4-FD167CD3EF6F")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopSetItemPriceExtendedPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly SetItemPriceAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopSetItemPriceExtended.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < PlayerShopSetItemPriceExtended.Length)
        {
            player.Logger.LogWarning("The price of {Player} is too short with {Length} bytes.", player.Name, packet.Length);
            return;
        }

        PlayerShopSetItemPriceExtended message = packet;
        var slot = message.ItemSlot;
        if (PlayerShopPriceEncoding.Decode(message.MoneyPrice, message.PriceItemType, message.RequiredItemAmount, player.GameContext.Configuration) is { } price)
        {
            await this._action.SetPriceAsync(player, slot, price).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogWarning("{Player} wants to be paid with {Type}, which doesn't exist.", player.Name, message.PriceItemType);
            await player.InvokeViewPlugInAsync<IItemPriceSetResponsePlugIn>(x => x.ItemPriceSetResponseAsync(slot, ItemPriceResult.Failed)).ConfigureAwait(false);
        }
    }
}
