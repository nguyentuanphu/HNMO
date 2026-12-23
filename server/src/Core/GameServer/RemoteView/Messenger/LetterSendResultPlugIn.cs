// <copyright file="LetterSendResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Messenger;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows whether a letter was sent.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Guid("C67CAD23-20BA-4CD7-BA4E-B672BEED427C")]
public class LetterSendResultPlugIn(RemotePlayer player) : ILetterSendResultPlugIn
{
    /// <inheritdoc />
    public ValueTask LetterSendResultAsync(LetterSendSuccess success, uint letterId)
        => player.Connection.SendLetterSendResponseAsync(letterId, success.ToPacketValue<LetterSendResponse.LetterSendRequestResult>());
}
