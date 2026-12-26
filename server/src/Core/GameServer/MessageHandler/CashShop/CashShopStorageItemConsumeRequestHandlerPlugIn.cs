// <copyright file="CashShopStorageItemConsumeRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Takes something out of the storage of the cash shop.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopStorageItemConsumeRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopStorageItemConsumeRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2D189ACC-EA7D-4816-83CD-9B5C04E45D67")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
public class CashShopStorageItemConsumeRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _actions = new();

    /// <inheritdoc />
    public override byte Key => CashShopStorageItemConsumeRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => CashShopStorageItemConsumeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        CashShopStorageItemConsumeRequest message = packet;
        return this._actions.UseStorageItemAsync(player, unchecked((int)message.BaseItemCode), unchecked((int)message.MainItemCode));
    }
}
