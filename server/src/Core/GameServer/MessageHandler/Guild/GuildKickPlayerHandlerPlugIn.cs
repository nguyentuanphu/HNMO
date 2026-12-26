// <copyright file="GuildKickPlayerHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Removes a member from the guild, or leaves it.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildKickPlayerHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildKickPlayerHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DDC7E221-C3A9-47C3-881E-DC59BEECC03E")]
public class GuildKickPlayerHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildKickPlayerAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildKickPlayerRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildKickPlayerRequest.GetRequiredSize(0) - 1;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GuildKickPlayerRequest message = packet;
        return this._action.KickPlayerAsync(player, message.PlayerName, message.SecurityCode);
    }
}
