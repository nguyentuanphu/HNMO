// <copyright file="CharacterWalkBaseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;

/// <summary>Lets a character walk, or stop. A packet without directions says where the client has stopped.</summary>
/// <remarks>
/// If there are fewer directions than steps, or none, the walk has no steps, and the player gets back to its place.
/// Unconfirmed: a step with a direction which doesn't exist doesn't move the character.
/// </remarks>
public abstract class CharacterWalkBaseHandlerPlugIn : PlayerPacketHandler
{
    private const int HeadLength = 6;

    /// <inheritdoc />
    protected override int MinimumLength => HeadLength;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        WalkRequest message = packet;
        var start = new Point(message.SourceX, message.SourceY);
        if (packet.Length > HeadLength)
        {
            var steps = GetSteps(start, message.StepCount, message.Directions);
            await player.WalkToAsync(steps.Length == 0 ? start : steps[^1].To, steps).ConfigureAwait(false);
        }
        else
        {
            player.Rotation = message.TargetRotation.ParseAsDirection();
            await player.StopWalkAtAsync(start).ConfigureAwait(false);
        }
    }

    private static WalkingStep[] GetSteps(Point from, int count, ReadOnlySpan<byte> directions)
    {
        if (count <= 0 || count > Walker.MaximumSteps || count > directions.Length * 2)
        {
            return [];
        }

        var result = new WalkingStep[count];
        for (var i = 0; i < count; i++)
        {
            var pair = directions[i / 2];
            var direction = ((byte)(i % 2 == 0 ? pair >> 4 : pair & 0x0F)).ParseAsDirection();
            var to = from.CalculateTargetPoint(direction);
            if (Math.Abs(to.X - from.X) > 1 || Math.Abs(to.Y - from.Y) > 1)
            {
                return [];
            }

            result[i] = new(from, to, direction);
            from = to;
        }

        return result;
    }
}
