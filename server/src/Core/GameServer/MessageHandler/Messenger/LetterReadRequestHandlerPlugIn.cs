// <copyright file="LetterReadRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Messenger;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Opens a letter.</summary>
[PlugIn]
[Guid("056FFD3B-567B-4787-9D07-2C9D8A5A7175")]
public class LetterReadRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly LetterReadRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => LetterReadRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => LetterReadRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ReadRequestAsync(player, ((LetterReadRequest)packet).LetterIndex);
}
