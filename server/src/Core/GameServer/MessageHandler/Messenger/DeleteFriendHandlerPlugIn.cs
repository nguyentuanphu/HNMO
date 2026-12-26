// <copyright file="DeleteFriendHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Ends a friendship.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DeleteFriendHandlerPlugIn_Name), Description = nameof(PlugInResources.DeleteFriendHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("82D21573-64BD-439E-9368-8FC227475942")]
public class DeleteFriendHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly DeleteFriendAction _action = new();

    /// <inheritdoc />
    public override byte Key => FriendDelete.Code;

    /// <inheritdoc />
    protected override int MinimumLength => FriendDelete.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.DeleteFriendAsync(player, ((FriendDelete)packet).FriendName);
}
