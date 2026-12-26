// <copyright file="DuelEndedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows that the duel is over for the player.
/// </summary>
/// <remarks>Missing: the number of the effect which the client also gets here, so it isn't sent. Unconfirmed: who watched, or has no room any more, gets no opponent.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelEndedPlugIn_Name), Description = nameof(PlugInResources.DuelEndedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4FBC822B-F35B-4CB1-AFE6-180243171074")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelEndedPlugIn(RemotePlayer player) : IDuelEndedPlugIn
{
    /// <inheritdoc />
    public ValueTask DuelEndedAsync()
    {
        var opponent = player.DuelRoom?.GetOpponent(player);
        return player.Connection.SendDuelEndAsync(opponent.GetId(player), opponent?.Name ?? string.Empty);
    }
}
