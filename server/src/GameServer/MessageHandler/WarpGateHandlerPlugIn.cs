// <copyright file="WarpGateHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.World;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Handler for warp gate packets.
/// This one is called when a player has entered a gate area, and sends a gate enter request.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.WarpGateHandlerPlugIn_Name), Description = nameof(PlugInResources.WarpGateHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("d8f56da4-774b-42af-96ac-12a10ea0187b")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
internal class WarpGateHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly WarpGateAction _warpAction = new();

    private readonly WizardTeleportAction _teleportAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => EnterGateRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < EnterGateRequest.Length)
        {
            return;
        }

        EnterGateRequest request = packet;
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