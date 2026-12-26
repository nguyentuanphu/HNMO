// <copyright file="CashShopItemBuyRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Buys a package of the cash shop.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopItemBuyRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopItemBuyRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("89EB6F90-0CB9-4F27-957A-B6D158D01660")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopItemBuyRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopItemBuyRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CashShopItemBuyRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CashShopItemBuyRequest message = packet;
        return this._actions.BuyAsync(player, unchecked((int)message.PackageMainIndex), unchecked((int)message.ProductMainIndex), message.CoinIndex.ToCoinType());
    }
}
