// <copyright file="CashShopStorageListRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Asks for a page of the storage of the cash shop.</summary>
/// <remarks>Unconfirmed: the packet has 9 or 10 bytes. The specifications differ, and only 9 are needed.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopStorageListRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopStorageListRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F4068073-8FA2-4F02-B80C-2FFF76B384FA")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopStorageListRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private const int NeededLength = 9;
    private const byte GiftStorage = (byte)'G';

    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopStorageListRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CashShopStorageListRequest message = packet;
        return this._actions.ShowStorageAsync(player, (int)Math.Min(message.PageIndex, int.MaxValue), message.InventoryType == GiftStorage);
    }
}
