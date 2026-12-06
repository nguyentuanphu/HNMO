// <copyright file="CharacterMoveBaseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;

/// <summary>
/// Abstract packet handler for move packets.
/// </summary>
internal abstract class CharacterMoveBaseHandlerPlugIn : IPacketHandlerPlugIn
{
    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public abstract byte Key { get; }

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < InstantMoveRequest.Length)
        {
            return;
        }

        // We don't move the player anymore by his request. This was usually requested after a player performed a skill.
        // However, it adds way for cheaters to move through the map.
        // So, we just allow it for developers when the debugger is attached.
        // When handling a skill which moves to the target, we'll handle the move on server-side, instead.
        // A player who can't move (frozen, stunned or asleep) keeps its position and its client is put back.
        InstantMoveRequest moveRequest = packet;
        await player.MoveByClientRequestAsync(new Point(moveRequest.TargetX, moveRequest.TargetY)).ConfigureAwait(false);
    }
}