// <copyright file="FriendAddResponseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for friend add response packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.FriendAddResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.FriendAddResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("171b8f75-3927-4325-b694-54130365e4a2")]
internal class FriendAddResponseHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly AddResponseAction _responseAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => FriendAddResponse.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < 4)
        {
            // Shorter than the part which is always there. The rest may be missing, depending on the client.
            return;
        }

        FriendAddResponse message = packet;
        await this._responseAction.ProceedResponseAsync(player, message.FriendRequesterName, message.Accepted).ConfigureAwait(false);
    }
}