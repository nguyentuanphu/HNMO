// <copyright file="CastleSiegeSeniorPacketHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using HNMO.GameLogic;

/// <summary>The base of the handlers for what the owner does at the senior of the castle. Without talking to the senior nothing happens.</summary>
public abstract class CastleSiegeSeniorPacketHandler : CastleSiegePacketHandler
{
    private const short Senior = 223;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => player.OpenedNpc?.Definition.Number == Senior ? base.HandleAsync(player, packet) : default;
}
