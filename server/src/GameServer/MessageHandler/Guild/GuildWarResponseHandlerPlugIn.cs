// <copyright file="GuildWarResponseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for guild master answer packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildWarResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildWarResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("50A96257-CD60-420F-A051-9022804241C0")]
internal class GuildWarResponseHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly GuildWarAnswerAction _answerAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => GuildWarResponse.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < GuildWarResponse.Length)
        {
            return;
        }

        GuildWarResponse response = packet;
        await this._answerAction.ProcessAnswerAsync(player, response.Accepted).ConfigureAwait(false);
    }
}