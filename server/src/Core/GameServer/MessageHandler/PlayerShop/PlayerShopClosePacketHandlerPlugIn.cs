// <copyright file="PlayerShopClosePacketHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Closes the own store.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerShopClosePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.PlayerShopClosePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3DD40F3A-37FA-4694-80FB-BF71B454D98E")]
[BelongsToGroup(StoreHandlerGroupPlugIn.GroupKey)]
public class PlayerShopClosePacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly CloseStoreAction _action = new();

    /// <inheritdoc />
    public override byte Key => PlayerShopClose.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CloseStoreAsync(player);
}
