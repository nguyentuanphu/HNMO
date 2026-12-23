// <copyright file="WarpGateBaseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Lets a player go through a gate, or teleport. Both have the same packet.</summary>
public abstract class WarpGateBaseHandlerPlugIn : PlayerPacketHandler
{
    private readonly WarpGateAction _gateAction = new();
    private readonly WizardTeleportAction _teleportAction = new();

    /// <summary>Goes through a gate, or teleports.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gateNumber">The number of the gate, or 0 for the skill.</param>
    /// <param name="target">The target of the skill.</param>
    /// <returns>The task.</returns>
    protected async ValueTask EnterAsync(Player player, int gateNumber, Point target)
    {
        if (gateNumber == 0)
        {
            await this._teleportAction.TryTeleportWithSkillAsync(player, target).ConfigureAwait(false);
        }
        else if (player.CurrentMap?.Definition.EnterGates.FirstOrDefault(x => x.Number == gateNumber) is { } gate)
        {
            await this._gateAction.EnterGateAsync(player, gate).ConfigureAwait(false);
        }
        else
        {
            player.Logger.LogWarning("The gate {Gate} of {Player} isn't on its map.", gateNumber, player.Name);
        }
    }
}
