// <copyright file="CharacterMoveBaseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;

/// <summary>Puts a character to another place without a walk. The plug-ins are off by default.</summary>
public abstract class CharacterMoveBaseHandlerPlugIn : PlayerPacketHandler
{
    /// <inheritdoc />
    protected override int MinimumLength => InstantMoveRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        InstantMoveRequest message = packet;
        return player.MoveByClientRequestAsync(new Point(message.TargetX, message.TargetY));
    }
}
