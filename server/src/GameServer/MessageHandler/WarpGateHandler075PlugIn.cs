// <copyright file="WarpGateHandler075PlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Handler for warp gate packets.
/// This one is called when a player has entered a gate area, and sends a gate enter request.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.WarpGateHandler075PlugIn_Name), Description = nameof(PlugInResources.WarpGateHandler075PlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("264CFC8C-30D1-4536-97FD-6811A9544997")]
internal class WarpGateHandler075PlugIn : IPacketHandlerPlugIn
{
    private readonly WarpGateAction _warpAction = new();

    private readonly WizardTeleportAction _teleportAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => EnterGateRequest075.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < EnterGateRequest075.Length)
        {
            return;
        }

        EnterGateRequest075 request = packet;
        var gateNumber = request.GateNumber;

        if (gateNumber == 0)
        {
            await this._teleportAction.TryTeleportWithSkillAsync(player, new Point(request.TeleportTargetX, request.TeleportTargetY)).ConfigureAwait(false);
            return;
        }

        var gate = player.SelectedCharacter?.CurrentMap?.EnterGates.FirstOrDefault(g => g.Number == gateNumber);
        if (gate is null)
        {
            player.Logger.LogWarning("Gate {0} not found in current map {1}", gateNumber, player.SelectedCharacter?.CurrentMap);

            // The game client waits for an answer: without one it stays on its loading screen, e.g. at a gate the host removed.
            await player.InvokeViewPlugInAsync<IMapChangePlugIn>(p => p.MapChangeFailedAsync()).ConfigureAwait(false);
            return;
        }

        await this._warpAction.EnterGateAsync(player, gate).ConfigureAwait(false);
    }
}