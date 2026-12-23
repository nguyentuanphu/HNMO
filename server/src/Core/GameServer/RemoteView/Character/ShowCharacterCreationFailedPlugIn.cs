// <copyright file="ShowCharacterCreationFailedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that a character couldn't be made.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("8FE59675-8625-4837-9872-E8D9C73471CD")]
public class ShowCharacterCreationFailedPlugIn(RemotePlayer player) : IShowCharacterCreationFailedPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCharacterCreationFailedAsync() => player.Connection.SendCharacterCreationFailedAsync();
}
