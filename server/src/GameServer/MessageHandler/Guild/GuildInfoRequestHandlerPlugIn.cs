// <copyright file="GuildInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for guild info request packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("cfea6fcb-0cf4-4c11-8730-3d25ec08b6b0")]
internal class GuildInfoRequestHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly GuildInfoRequestAction _requestAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => GuildInfoRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < GuildInfoRequest.Length)
        {
            return;
        }

        GuildInfoRequest request = packet;
        await this._requestAction.RequestGuildInfoAsync(player, request.GuildId).ConfigureAwait(false);
    }
}