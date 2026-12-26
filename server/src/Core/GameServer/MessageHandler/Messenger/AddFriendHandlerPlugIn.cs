// <copyright file="AddFriendHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks somebody for friendship.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AddFriendHandlerPlugIn_Name), Description = nameof(PlugInResources.AddFriendHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("302870DB-59CC-4CF8-B5ED-B0EFA9F6CCBC")]
public class AddFriendHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly AddFriendAction _action = new();

    /// <inheritdoc />
    public override byte Key => FriendAddRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => FriendAddRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.AddFriendAsync(player, ((FriendAddRequest)packet).FriendName);
}
