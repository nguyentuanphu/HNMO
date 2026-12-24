// <copyright file="CastleSiegePacketHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CastleSiege;

using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;

/// <summary>The base of the handlers which need the castle siege. Without one they usually do nothing.</summary>
public abstract class CastleSiegePacketHandler : PlayerPacketHandler
{
    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => CastleSiegePlugIn.GetContext(player.GameContext) is { } siege ? this.HandleAsync(player, siege, packet) : this.HandleWithoutSiegeAsync(player, packet);

    /// <summary>Handles a packet.</summary>
    /// <param name="player">The player whose client has sent it.</param>
    /// <param name="siege">The castle siege.</param>
    /// <param name="packet">The whole packet.</param>
    /// <returns>The task.</returns>
    protected abstract ValueTask HandleAsync(Player player, CastleSiegeContext siege, Memory<byte> packet);

    /// <summary>Handles a packet if there is no castle siege, or if it isn't ready yet.</summary>
    /// <param name="player">The player whose client has sent it.</param>
    /// <param name="packet">The whole packet.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask HandleWithoutSiegeAsync(Player player, Memory<byte> packet) => default;
}
