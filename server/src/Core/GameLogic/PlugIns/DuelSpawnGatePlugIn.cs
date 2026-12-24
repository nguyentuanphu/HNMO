// <copyright file="DuelSpawnGatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Lets the two who fight a duel come back at their own gate.</summary>
/// <remarks>Unconfirmed: that everybody has the own gate, and that it still counts while the result is shown.</remarks>
[Guid("1D2C8B5A-4E7F-4C93-8B21-6A0E5D9F3C74")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelSpawnGatePlugIn_Name), Description = nameof(PlugInResources.DuelSpawnGatePlugIn_Description), ResourceType = typeof(PlugInResources))]
public class DuelSpawnGatePlugIn : IPlayerSpawnGateSelectionPlugIn
{
    /// <inheritdoc />
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        if (player.DuelRoom is { State: DuelState.DuelStarted or DuelState.DuelFinished } room && room.GetOpponent(player) is not null)
        {
            args.Gate = player == room.Requester ? room.Area.FirstPlayerGate : room.Area.SecondPlayerGate;
        }

        return default;
    }
}
