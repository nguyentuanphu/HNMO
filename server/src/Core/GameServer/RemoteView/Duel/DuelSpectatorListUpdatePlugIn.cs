// <copyright file="DuelSpectatorListUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows who watches the duel. There is place for ten names.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelSpectatorListUpdatePlugIn_Name), Description = nameof(PlugInResources.DuelSpectatorListUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1A8EC472-6924-4150-9B4C-4352AFF03AC0")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelSpectatorListUpdatePlugIn(RemotePlayer player) : IDuelSpectatorListUpdatePlugIn
{
    private const int MaximumSpectators = 10;

    /// <inheritdoc />
    public ValueTask UpdateSpectatorListAsync(IList<Player> spectators)
    {
        string[] names = [.. spectators.Take(MaximumSpectators).Select(x => x.Name)];
        return player.Connection.SendPacketAsync(DuelSpectatorListRef.Length, data =>
        {
            var packet = new DuelSpectatorListRef(data) { Count = (byte)names.Length };
            for (var i = 0; i < names.Length; i++)
            {
                var entry = packet[i];
                entry.Name = names[i];
            }
        });
    }
}
