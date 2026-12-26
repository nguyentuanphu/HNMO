// <copyright file="LevelUpPointsExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using HNMO.Network;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Extensions for the unspent level-up points in the messages to the client.
/// </summary>
internal static class LevelUpPointsExtensions
{
    /// <summary>
    /// Sends the level-up points with 32 bits, if there are more than fit into the 16 bits of the message before.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="levelUpPoints">The unspent level-up points.</param>
    public static async ValueTask SendLargeLevelUpPointsAsync(this IConnection connection, int levelUpPoints)
    {
        if (levelUpPoints > ushort.MaxValue)
        {
            await connection.SendHnmoLevelUpPointsAsync((uint)levelUpPoints).ConfigureAwait(false);
        }
    }
}
