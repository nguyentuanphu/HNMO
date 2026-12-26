// <copyright file="IllusionTempleStateViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Views.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the points and the own team in the Illusion Temple.</summary>
/// <remarks>Unconfirmed: the numbers of the teams (0 and 1).</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleStateViewPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleStateViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0FD01C6D-AEAB-4F06-8CFC-AC0E89C7B526")]
public class IllusionTempleStateViewPlugIn(RemotePlayer player) : IIllusionTempleStateViewPlugin
{
    /// <summary>More don't fit into the length of the packet, which has only one byte.</summary>
    private const int MaximumTeamMates = 40;

    /// <inheritdoc />
    public ValueTask UpdateStateAsync(TimeSpan remainingTime, byte alliedForcesPoints, byte illusionForcesPoints, IllusionTempleTeam ownTeam, IReadOnlyCollection<(ushort PlayerId, byte MapNumber, byte PositionX, byte PositionY)> teamMates, (ushort PlayerId, byte PositionX, byte PositionY)? relicCarrier)
    {
        var shown = teamMates.Take(MaximumTeamMates).ToArray();
        var (carrier, x, y) = relicCarrier ?? (CastleStates.NoOwner, byte.MaxValue, byte.MaxValue);
        return player.Connection.SendPacketAsync(IllusionTempleStateRef.GetRequiredSize(shown.Length), data =>
        {
            var packet = new IllusionTempleStateRef(data)
            {
                RemainingSeconds = remainingTime.ToSeconds().ToShort(),
                RelicCarrierId = carrier,
                PositionX = x,
                PositionY = y,
                AlliedForcesPoints = alliedForcesPoints,
                IllusionForcesPoints = illusionForcesPoints,
                MyTeam = (byte)ownTeam,
                PartyCount = (byte)shown.Length,
            };
            for (var i = 0; i < shown.Length; i++)
            {
                var entry = packet[i];
                (entry.PlayerId, entry.MapNumber, entry.PositionX, entry.PositionY) = shown[i];
            }
        });
    }
}
