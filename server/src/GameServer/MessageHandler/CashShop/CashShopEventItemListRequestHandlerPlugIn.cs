// <copyright file="CashShopEventItemListRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for cash shop event item list requests (0xD2, 0x13 identifier).
/// Replies with an empty event item list (<c>Count = 0</c>) so clients clear
/// <c>m_bIsRequestEventPackage</c> and never leave categories stuck silently.
/// </summary>
[PlugIn]
[Display(Name = "CashShopEventItemListRequestHandlerPlugIn", Description = "Answers cash shop event item list requests (0xD2, 0x13) with an empty list.")]
[Guid("6C9D8B2A-4E15-4D3A-9C7B-2F1E8A4D3B19")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
internal class CashShopEventItemListRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => CashShopEventItemListRequest.SubCode;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < CashShopEventItemListRequest.Length)
        {
            return;
        }

        if (player is RemotePlayer { Connection: { } connection })
        {
            await connection.SendCashShopEventItemListCountAsync(0).ConfigureAwait(false);
        }
    }
}
