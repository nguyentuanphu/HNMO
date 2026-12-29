// <copyright file="CashShopItemGiftRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Buys a package of the cash shop for somebody else.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopItemGiftRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopItemGiftRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7C363101-6708-4787-9762-9FECF78D7710")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopItemGiftRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopItemGiftRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CashShopItemGiftRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CashShopItemGiftRequest message = packet;
        var packageSequence = unchecked((int)message.PackageMainIndex);
        var priceSequence = unchecked((int)message.ProductMainIndex);
        return this._actions.GiftAsync(
            player,
            packageSequence,
            priceSequence,
            message.CoinIndex.ToCoinType(),
            message.GiftReceiverName,
            message.GiftText,
            expectedPrice: CashShopActions.GetShownPrice(player, packageSequence, priceSequence));
    }
}
