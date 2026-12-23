// <copyright file="ShowCharacterDeleteResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether a character was deleted.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("303AF9EF-4F7D-4E07-9976-A0241311E50D")]
public class ShowCharacterDeleteResponsePlugIn(RemotePlayer player) : IShowCharacterDeleteResponsePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCharacterDeleteResponseAsync(CharacterDeleteResult result)
        => player.Connection.SendCharacterDeleteResponseAsync((CharacterDeleteResponse.CharacterDeleteResult)result);
}
