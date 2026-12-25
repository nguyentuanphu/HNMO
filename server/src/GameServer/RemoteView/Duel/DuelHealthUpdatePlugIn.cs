// <copyright file="DuelHealthUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// The default implementation of the <see cref="IDuelHealthUpdatePlugIn"/> which is forwarding everything to the game client with specific data packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelHealthUpdatePlugIn_Name), Description = nameof(PlugInResources.DuelHealthUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("40CE7F73-F9DF-4F4E-BBCE-04938604A72C")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelHealthUpdatePlugIn : IDuelHealthUpdatePlugIn
{
    private readonly RemotePlayer _player;

    /// <summary>
    /// Initializes a new instance of the <see cref="DuelHealthUpdatePlugIn"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public DuelHealthUpdatePlugIn(RemotePlayer player) => this._player = player;

    /// <inheritdoc />
    public async ValueTask UpdateHealthAsync(DuelRoom duelRoom)
    {
        var player1 = this._player == duelRoom.Opponent ? duelRoom.Opponent : duelRoom.Requester;
        var player2 = this._player == duelRoom.Opponent ? duelRoom.Requester : duelRoom.Opponent;

        if (player1.Attributes is not { } player1Attributes || player2.Attributes is not { } player2Attributes)
        {
            // One of the players just left the game.
            return;
        }

        await this._player.Connection.SendDuelHealthUpdateAsync(
                player1.GetId(this._player),
                player2.GetId(this._player),
                CalculatePercentage(player1Attributes, Stats.CurrentHealth, Stats.MaximumHealth),
                CalculatePercentage(player2Attributes, Stats.CurrentHealth, Stats.MaximumHealth),
                CalculatePercentage(player1Attributes, Stats.CurrentShield, Stats.MaximumShield),
                CalculatePercentage(player2Attributes, Stats.CurrentShield, Stats.MaximumShield))
            .ConfigureAwait(false);
    }

    private static byte CalculatePercentage(IAttributeSystem attributes, AttributeDefinition currentStat, AttributeDefinition maximumStat)
    {
        var maximum = attributes[maximumStat];
        return maximum > 0
            ? (byte)Math.Clamp(attributes[currentStat] * 100.0 / maximum, 0.0, 100.0)
            : (byte)0;
    }
}
