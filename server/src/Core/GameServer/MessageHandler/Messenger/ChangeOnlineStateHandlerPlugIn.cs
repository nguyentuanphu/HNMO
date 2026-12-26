// <copyright file="ChangeOnlineStateHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Shows or hides the player to the friends.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChangeOnlineStateHandlerPlugIn_Name), Description = nameof(PlugInResources.ChangeOnlineStateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("FF1D0B4E-4748-4EE0-B68E-F42B700C0F63")]
public class ChangeOnlineStateHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ChangeOnlineStateAction _action = new();

    /// <inheritdoc />
    public override byte Key => SetFriendOnlineState.Code;

    /// <inheritdoc />
    protected override int MinimumLength => SetFriendOnlineState.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.SetOnlineStateAsync(player, ((SetFriendOnlineState)packet).OnlineState);
}
