// <copyright file="ShowDialogPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Lets the client open a dialog.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the category is the kind of the command, and the dialog its first value.</remarks>
[PlugIn]
[Guid("DCAB5737-2B44-408F-A14D-C0FD3B5F6516")]
public class ShowDialogPlugIn(RemotePlayer player) : IShowDialogPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowDialogAsync(byte categoryNumber, byte dialogNumber) => player.Connection.SendServerCommandAsync(categoryNumber, dialogNumber, 0);
}
