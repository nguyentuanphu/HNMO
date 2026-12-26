// <copyright file="DoppelgangerEventViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using DoppelgangerResult = HNMO.GameLogic.MiniGames.DoppelgangerResult;
using DoppelgangerResultPacket = HNMO.Network.Packets.ServerToClient.DoppelgangerResult;

/// <summary>Shows a game with Doppelgangers.</summary>
/// <remarks>Unconfirmed: the result has no experience, because the view doesn't get it. The specification has up to 255 players in one packet, but only 61 fit into it.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DoppelgangerEventViewPlugIn_Name), Description = nameof(PlugInResources.DoppelgangerEventViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5C0B7E2A-9D41-4F6B-A8E3-2F7C1D93B460")]
public class DoppelgangerEventViewPlugIn(RemotePlayer player) : IDoppelgangerEventViewPlugIn
{
    /// <summary>More don't fit into the length of the packet, which has only one byte.</summary>
    private const int MaximumPlayers = 61;

    /// <inheritdoc />
    public ValueTask ShowStateAsync(DoppelgangerState state) => player.Connection.SendDoppelgangerStateUpdateAsync(state switch
    {
        DoppelgangerState.Waiting => DoppelgangerStateUpdate.DoppelgangerState.Waiting,
        DoppelgangerState.Ready => DoppelgangerStateUpdate.DoppelgangerState.Ready,
        DoppelgangerState.Playing => DoppelgangerStateUpdate.DoppelgangerState.Playing,
        _ => DoppelgangerStateUpdate.DoppelgangerState.Ended,
    });

    /// <inheritdoc />
    public ValueTask ShowMonsterPositionAsync(int position) => player.Connection.SendDoppelgangerMonsterPositionAsync(ToPathPosition(position));

    /// <inheritdoc />
    public ValueTask ShowIceWalkerAsync(int position)
        => player.Connection.SendDoppelgangerIceWalkerStateAsync(DoppelgangerIceWalkerState.IceWalkerState.Appeared, ToPathPosition(position));

    /// <inheritdoc />
    public ValueTask HideIceWalkerAsync() => player.Connection.SendDoppelgangerIceWalkerStateAsync(DoppelgangerIceWalkerState.IceWalkerState.Disappeared, 0);

    /// <inheritdoc />
    public ValueTask ShowIceWalkerCountdownAsync() => player.Connection.SendUpdateMiniGameStateAsync(UpdateMiniGameState.MiniGameTypeState.DoppelgangerIceWalkerCountdown);

    /// <inheritdoc />
    public ValueTask ShowPlayInfoAsync(TimeSpan remainingTime, IReadOnlyCollection<(Player Player, int Position)> players)
    {
        var shown = players.Take(MaximumPlayers).ToArray();
        return player.Connection.SendPacketAsync(DoppelgangerPlayInfoRef.GetRequiredSize(shown.Length), data =>
        {
            var packet = new DoppelgangerPlayInfoRef(data) { RemainingSeconds = remainingTime.ToSeconds().ToShort(), PlayerCount = (byte)shown.Length };
            for (var i = 0; i < shown.Length; i++)
            {
                var entry = packet[i];
                entry.PlayerId = shown[i].Player.GetId(player);
                entry.MapNumber = (byte)(shown[i].Player.CurrentMap?.Definition.Number ?? 0);
                entry.Position = ToPathPosition(shown[i].Position);
            }
        });
    }

    /// <inheritdoc />
    public ValueTask ShowMonsterGoalAsync(int goalCount, int maximumGoalCount) => player.Connection.SendDoppelgangerMonsterGoalAsync(maximumGoalCount.ToByte(), goalCount.ToByte());

    /// <inheritdoc />
    public ValueTask ShowResultAsync(DoppelgangerResult result)
        => player.Connection.SendDoppelgangerResultAsync(result.ToPacketValue<DoppelgangerResultPacket.ResultType>(), 0);

    private static byte ToPathPosition(int position) => (byte)Math.Clamp(position, 0, IDoppelgangerEventViewPlugIn.MaximumPathPosition);
}
