// <copyright file="HnmoClientDeviceHandlerPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for the client's device id (<see cref="HnmoClientDevice"/>), which the web game sends just before the
/// login. The window limit per computer and device bans use it; a client which sends none is never limited by them.
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoClientDeviceHandlerPlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoClientDeviceHandlerPlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("5B0C7E52-1F0E-4B7A-9C36-6D9A2E84C1F7")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal class HnmoClientDeviceHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => HnmoClientDevice.SubCode;

    /// <inheritdoc/>
    /// <remarks>The first id of a connection counts, and only before the login: nobody changes computers while playing.</remarks>
    public ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length >= HnmoClientDevice.Length
            && player is RemotePlayer { ClientMachineId: null } remotePlayer
            && player.PlayerState.CurrentState.IsWaitingForLogin()
            && Guid.TryParseExact(((HnmoClientDevice)packet).DeviceId, "D", out var deviceId)
            && deviceId != Guid.Empty)
        {
            remotePlayer.ClientMachineId = deviceId.ToString("D");
        }

        return ValueTask.CompletedTask;
    }
}
