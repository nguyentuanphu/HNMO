// <copyright file="DuelHealthUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows the health and the shield of both players in percent.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelHealthUpdatePlugIn_Name), Description = nameof(PlugInResources.DuelHealthUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("40CE7F73-F9DF-4F4E-BBCE-04938604A72C")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
public class DuelHealthUpdatePlugIn(RemotePlayer player) : IDuelHealthUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateHealthAsync(DuelRoom duelRoom) => player.Connection.SendDuelHealthUpdateAsync(
        duelRoom.Requester.GetId(player),
        duelRoom.Opponent.GetId(player),
        GetPercentage(duelRoom.Requester, Stats.CurrentHealth, Stats.MaximumHealth),
        GetPercentage(duelRoom.Opponent, Stats.CurrentHealth, Stats.MaximumHealth),
        GetPercentage(duelRoom.Requester, Stats.CurrentShield, Stats.MaximumShield),
        GetPercentage(duelRoom.Opponent, Stats.CurrentShield, Stats.MaximumShield));

    private static byte GetPercentage(Player fighter, AttributeDefinition current, AttributeDefinition maximum)
    {
        if (fighter.Attributes is not { } attributes)
        {
            return 0;
        }

        var max = attributes[maximum];
        var value = attributes[current];
        if (!float.IsFinite(max) || max <= 0f || float.IsNaN(value) || value <= 0f)
        {
            return 0;
        }

        var min = current == Stats.CurrentHealth ? 1 : 0;
        return (byte)Math.Clamp((double)value / max * 100.0, min, 100);
    }
}
