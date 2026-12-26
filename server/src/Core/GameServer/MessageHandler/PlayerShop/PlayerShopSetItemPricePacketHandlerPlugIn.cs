// <copyright file="PlayerShopSetItemPricePacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.PlayerShop;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Sets the price of an item in money.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopSetItemPricePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopSetItemPricePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0E78ADBD-4B3D-4D3E-B5B1-34FA66BFC854")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopSetItemPricePacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly SetItemPriceAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopSetItemPrice.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => PlayerShopSetItemPrice.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PlayerShopSetItemPrice message = packet;
        return this._action.SetPriceAsync(player, message.ItemSlot, unchecked((int)message.Price));
    }
}
