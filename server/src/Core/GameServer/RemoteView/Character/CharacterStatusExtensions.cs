// <copyright file="CharacterStatusExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using CharacterStatus = HNMO.Network.Packets.ServerToClient.CharacterStatus;
using ServerStatus = HNMO.DataModel.Entities.CharacterStatus;

/// <summary>Converts the status of characters.</summary>
public static class CharacterStatusExtensions
{
    /// <summary>Gets the status as the client knows it.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The status.</returns>
    public static CharacterStatus Convert(this ServerStatus status) => status switch
    {
        ServerStatus.Normal => CharacterStatus.Normal,
        ServerStatus.Banned => CharacterStatus.Banned,
        ServerStatus.GameMaster => CharacterStatus.GameMaster,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };
}
